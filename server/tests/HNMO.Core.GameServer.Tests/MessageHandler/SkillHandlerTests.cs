// <copyright file="SkillHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Views.Character;
using HNMO.Pathfinding;
using ModelBuilder = HNMO.GameLogic.Tests.Bridge.ModelBuilder;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets with which skills are used.</summary>
[TestFixture]
internal class SkillHandlerTests : HandlerTestBase
{
    private const int Health = 10000;
    private readonly List<Monster> _monsters = [];

    /// <summary>Ends the monsters.</summary>
    [TearDown]
    public void EndMonsters()
    {
        this._monsters.ForEach(x => x.Dispose());
        this._monsters.Clear();
    }

    /// <summary>A skill on a target. Old clients name its place in the list.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="packet">The packet; "0304" is the target.</param>
    /// <param name="isHit">Whether the target is hit.</param>
    [TestCase("6.3", "C3 19 00 09 0304", true)]
    [TestCase("6.3", "C3 19 00 08 0304", false)]
    [TestCase("6.3", "C3 19 00 09 0305", false)]
    [TestCase("6.3", "C3 19 00 09 03", false)]
    [TestCase("0.97", "C3 19 01 0304", true)]
    [TestCase("0.97", "C3 19 02 0304", false)]
    [TestCase("0.97", "C3 19 01 03", false)]
    [TestCase("0.75", "C1 19 01 0304", true)]
    [TestCase("0.75", "C1 19 02 0304", false)]
    [TestCase("0.75", "C1 19 01 03", false)]
    public async Task TargetedAsync(string version, string packet, bool isHit)
    {
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        await this.LearnAsync(5, SkillType.PassiveBoost).ConfigureAwait(false);
        await this.LearnAsync(9, SkillType.DirectHit).ConfigureAwait(false);
        var target = await this.SpawnAsync(101).ConfigureAwait(false);
        await this.SendAsync(WithTarget(packet, target)).ConfigureAwait(false);
        Assert.That(Lost(target) > 0, Is.EqualTo(isHit));
    }

    /// <summary>The place in the list stays the same when another skill goes away.</summary>
    [Test]
    public async Task SkillIndexAsync()
    {
        await this.EnterAsync(Oldest).ConfigureAwait(false);
        var first = await this.LearnAsync(5, SkillType.PassiveBoost).ConfigureAwait(false);
        var second = await this.LearnAsync(9, SkillType.DirectHit).ConfigureAwait(false);
        var view = this.Player.ViewPlugIns.GetPlugIn<ISkillListViewPlugIn>()!;
        await view.RemoveSkillAsync(first).ConfigureAwait(false);
        Assert.That(Enumerable.Range(0, 3).Select(x => view.GetSkillByIndex((byte)x)), Is.EqualTo(new[] { null, second, null }));
    }

    /// <summary>A skill at a place, whose targets the client names afterwards.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="use">The packet with which the skill is used.</param>
    /// <param name="hit">The packet with the targets; "0304" is one of them.</param>
    /// <param name="hits">How often it's hit.</param>
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 01 0304 05", 1)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 02 0304 05 0304 05", 2)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 02 0304 05 0304", 0, TestName = "VP-SKILL-02: a target is missing")]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 01 0304 06", 0)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 08 65 6E 01 01 0304 05", 0)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 00 65 6E 01 01 0304 05", 1)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 00", "C3 DB 00 09 65 6E 01 01 0304 00", 1)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 02 0304 05 0304 06", 1)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 02 0304 06 0304 05", 0)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00", "C3 DB 00 09 65 6E 01 01 0304 00", 0)]
    [TestCase("6.3", "C3 1E 00 08 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 01 0304 05", 0)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09 65 6E 01 00", 0)]
    [TestCase("6.3", "C3 1E 00 09 65 6E 07 00 00 00 00 05", "C3 DB 00 09", 0)]
    [TestCase("0.97", "C3 1E 01 65 6E 07", "C3 1D 01 65 6E 01 01 0304", 1)]
    [TestCase("0.97", "C3 1E 01 65 6E 07", "C3 1D 01 65 6E 01 02 0304 0304", 2)]
    [TestCase("0.97", "C3 1E 01 65 6E 07", "C3 1D 01 65 6E 01 02 0304 03", 0)]
    [TestCase("0.97", "C3 1E 01 65 6E 07", "C3 1D 02 65 6E 01 01 0304", 0)]
    [TestCase("0.97", "C3 1E 01 65 6E 07", "C3 1D 01 65 6E 01", 0)]
    [TestCase("0.97", "C3 1E 02 65 6E 07", "C3 1D 01 65 6E 01 01 0304", 0)]
    [TestCase("0.97", "C3 1E 01 65 6E", "C3 1D 01 65 6E 01 01 0304", 0)]
    [TestCase("0.75", "C1 1E 01 65 6E 07", "C1 1D 01 65 6E 01 0304", 1)]
    [TestCase("0.75", "C1 1E 01 65 6E 07", "C1 1D 01 65 6E 02 0304 0304", 2)]
    [TestCase("0.75", "C1 1E 01 65 6E 07", "C1 1D 01 65 6E 02 0304 03", 0)]
    [TestCase("0.75", "C1 1E 01 65 6E 07", "C1 1D 02 65 6E 01 0304", 0)]
    [TestCase("0.75", "C1 1E 01 65 6E 07", "C1 1D 01 65 6E", 0)]
    [TestCase("0.75", "C1 1E 01 65 6E", "C1 1D 01 65 6E 01 0304", 0)]
    public async Task AreaAsync(string version, string use, string hit, int hits)
    {
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        await this.LearnAsync(5, SkillType.PassiveBoost).ConfigureAwait(false);
        await this.LearnAsync(9, SkillType.AreaSkillExplicitHits).ConfigureAwait(false);
        var target = await this.SpawnAsync(101).ConfigureAwait(false);
        await this.SendAsync(use).ConfigureAwait(false);
        Assert.That(Lost(target), Is.Zero);
        var packets = await this.SendAsync(WithTarget(hit, target)).ConfigureAwait(false);
        Assert.That(Lost(target), HasHits(hits));
        Assert.That(packets.Select(CodeOf), Has.None.EqualTo("14"));
        Assert.That(this.Problems, Is.Empty);
    }

    /// <summary>The same use of a skill counts once. A skill which hits by itself doesn't care about the number.</summary>
    /// <param name="type">The kind of skill.</param>
    /// <param name="uses">How often two equal packets use it.</param>
    [TestCase(SkillType.AreaSkillExplicitHits, 1)]
    [TestCase(SkillType.AreaSkillAutomaticHits, 2)]
    public async Task SameUseAsync(SkillType type, int uses)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.LearnAsync(9, type).ConfigureAwait(false);
        var count = 0;
        for (var i = 0; i < 2; i++)
        {
            count += (await this.SendAsync("C3 1E 00 09 65 6E 07 00 00 00 00 05").ConfigureAwait(false)).Count(x => CodeOf(x) == "1E");
        }

        Assert.That(count, Is.EqualTo(uses));
    }

    /// <summary>The numbers of the uses go up one by one. A packet with hits counts too, if one of them belongs to a use.</summary>
    [Test]
    public async Task CountedUsesAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.LearnAsync(9, SkillType.AreaSkillExplicitHits).ConfigureAwait(false);
        var target = await this.SpawnAsync(101).ConfigureAwait(false);
        Assert.That(await this.UseAsync(49).ConfigureAwait(false), Is.True);
        await this.SendAsync(WithTarget("C3 DB 00 09 65 6E 01 01 0304 31", target)).ConfigureAwait(false);
        Assert.That(Lost(target), HasHits(1));
        Assert.That((await this.UseAsync(50).ConfigureAwait(false), await this.UseAsync(1).ConfigureAwait(false)), Is.EqualTo((false, true)));

        // The same packet, hits of an unknown use, and one without targets don't count.
        foreach (var packet in new[] { "C3 DB 00 09 65 6E 01 01 0304 31", "C3 DB 00 09 65 6E 02 01 0304 07", "C3 DB 00 09 65 6E 03 00" })
        {
            await this.SendAsync(WithTarget(packet, target)).ConfigureAwait(false);
        }

        Assert.That(Lost(target), HasHits(1));
        Assert.That(await this.UseAsync(2).ConfigureAwait(false), Is.True);

        // Too late, but it counts.
        this.World.Clock.Shift += TimeSpan.FromSeconds(11);
        await this.SendAsync(WithTarget("C3 DB 00 09 65 6E 01 01 0304 02", target)).ConfigureAwait(false);
        Assert.That(Lost(target), HasHits(1));
        Assert.That((await this.UseAsync(3).ConfigureAwait(false), await this.UseAsync(4).ConfigureAwait(false)), Is.EqualTo((false, true)));
    }

    /// <summary>The place, the direction and the named target reach the skill.</summary>
    [Test]
    public async Task ValuesOfUseAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.LearnAsync(9, SkillType.AreaSkillExplicitTarget).ConfigureAwait(false);
        var (first, second) = (await this.SpawnAsync(101).ConfigureAwait(false), await this.SpawnAsync(102).ConfigureAwait(false));
        var packets = await this.SendAsync(WithTarget("C3 1E 00 09 65 6E 07 00 00 0304 05", second)).ConfigureAwait(false);
        Assert.That(packets.First(x => CodeOf(x) == "1E")[^3..], Is.EqualTo(new byte[] { 0x65, 0x6E, 0x07 }));
        Assert.That(Lost(first), Is.Zero);
        Assert.That(Lost(second), HasHits(1));
    }

    /// <summary>The client forgets a target which the player doesn't see. An unknown one is ignored.</summary>
    [Test]
    public async Task UnseenTargetAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.LearnAsync(9, SkillType.AreaSkillExplicitHits).ConfigureAwait(false);
        var target = await this.SpawnAsync(150).ConfigureAwait(false);
        await this.SendAsync("C3 1E 00 09 65 6E 07 00 00 00 00 05").ConfigureAwait(false);
        var packets = await this.SendAsync(WithTarget("C3 DB 00 09 65 6E 01 02 0304 05 0305 05", target)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { Hex($"C1 06 14 01 {target.Id:X4}") }));
    }

    /// <summary>VP-MCANCEL-01 and 02: only a few effects can be ended by the player.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="number">The number of the skill.</param>
    /// <param name="isLearned">Whether the player still has the skill.</param>
    /// <param name="isEnded">Whether the effect ends.</param>
    [TestCase("C1 1B 00 4D", 77, true, true)]
    [TestCase("C1 1B 00 4D 02 00", 77, true, true)]
    [TestCase("C1 1B 00 E9", 233, true, true)]
    [TestCase("C1 1B 01 7C", 380, true, true)]
    [TestCase("C1 1B 01 7F", 383, true, true)]
    [TestCase("C1 1B 01 B9", 441, true, true)]
    [TestCase("C1 1B 00 1C", 28, true, false)]
    [TestCase("C1 1B 00", 77, true, false)]
    [TestCase("C1 1B 00 4D", 77, false, false)]
    public async Task CancelEffectAsync(string packet, short number, bool isLearned, bool isEnded)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 6, Name = "Arrows" };
        if (isLearned)
        {
            (await this.LearnAsync(number, SkillType.Buff).ConfigureAwait(false)).MagicEffectDef = effect;
        }

        await this.Player.MagicEffectList.AddEffectAsync(new GameLogic.MagicEffect(effect, TimeSpan.FromMinutes(1), [])).ConfigureAwait(false);
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(this.Player.MagicEffectList.HasEffect(6), Is.EqualTo(!isEnded));
    }

    /// <summary>A rage fighter asks for the targets, shows the attack and hits them. There the skill has no number.</summary>
    [Test]
    public async Task RageAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.LearnAsync(260, SkillType.AreaSkillExplicitHits).ConfigureAwait(false);
        var (near, far) = (await this.SpawnAsync(101).ConfigureAwait(false), await this.SpawnAsync(107).ConfigureAwait(false));
        Assert.That(await this.SendAsync(WithTarget("C1 4B 01 04 03", near)).ConfigureAwait(false), Is.Empty);
        Assert.That((await this.SendAsync(WithTarget("C1 4B 01 04 0304", near)).ConfigureAwait(false)).Select(CodeOf), Does.Contain("4B"));

        Assert.That((await this.SendAsync(WithTarget("C3 4A 01 04 00 0304", near)).ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "4A" }));
        foreach (var (packet, target) in new[] { ("C3 4A 01 04 00 0304", far), ("C3 4A 01 05 00 0304", near), ("C3 4A 01 04 00 0305", near), ("C3 4A 01 04 00 03", near) })
        {
            Assert.That(await this.SendAsync(WithTarget(packet, target)).ConfigureAwait(false), Is.Empty, packet);
        }

        await this.SendAsync(WithTarget("C3 DB 00 00 65 6E 01 01 0304 09", near)).ConfigureAwait(false);
        Assert.That(Lost(near), Is.Zero, "The use had no number, so only hits without one belong to it.");
        await this.SendAsync(WithTarget("C3 DB 00 00 65 6E 01 01 0304 00", near)).ConfigureAwait(false);
        Assert.That(Lost(near), HasHits(1));
    }

    /// <summary>A member of the party is brought to a place.</summary>
    [Test]
    public async Task TeleportMemberAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.LearnAsync(15, SkillType.Other).ConfigureAwait(false);
        var member = await this.OtherAsync().ConfigureAwait(false);
        this.World.PartyManager.CreateParty(this.Player, member);
        await this.SendAsync($"C3 B0 {member.Id:X4} 66").ConfigureAwait(false);
        Assert.That(member.Position, Is.EqualTo(new Point(101, 110)));
        await this.SendAsync($"C3 B0 {member.Id:X4} 66 70").ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(member.Position, Is.EqualTo(new Point(102, 112)));
    }

    private static string WithTarget(string packet, IIdentifiable target)
        => packet.Replace("0304", $"{target.Id:X4}", StringComparison.Ordinal).Replace("0305", $"{target.Id + 9:X4}", StringComparison.Ordinal);

    /// <summary>A hit takes something between 100 and 150.</summary>
    private static NUnit.Framework.Constraints.RangeConstraint HasHits(int count) => Is.InRange(count * 100f, count * 150f);

    private static float Lost(Monster monster) => Health - monster.CurrentHealth;

    private async Task<Monster> SpawnAsync(byte x)
    {
        var definition = MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, Health));
        definition.MoveDelay = TimeSpan.FromHours(1);
        var result = new Monster(new Model.MonsterSpawnArea { X1 = x, X2 = x, Y1 = 110, Y2 = 110 }, definition, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock, randomizer: this.World.Random);
        this._monsters.Add(result);
        await result.SpawnAsync().ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        return result;
    }

    /// <summary>Uses the skill 9 with a number.</summary>
    private async Task<bool> UseAsync(byte counter)
        => (await this.SendAsync($"C3 1E 00 09 65 6E 07 00 00 00 00 {counter:X2}").ConfigureAwait(false)).Any(x => CodeOf(x) == "1E");

    private async Task<Model.Skill> LearnAsync(short number, SkillType type)
    {
        if (this.Player.SkillList!.Skills.Count == 0)
        {
            foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 1000f), (Stats.AttackRatePvm, 100000f), (Stats.AttackDamageIncrease, 1f), (Stats.SkillMultiplier, 1f) })
            {
                this.Player.Attributes!.AddElement(new SimpleElement(value, AggregateType.AddRaw), attribute);
            }
        }

        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = number, Name = $"Skill {number}", SkillType = type, Range = 4, DamageType = DamageType.Physical, AttackDamage = 100 };
        this.World.Configuration.Skills.Add(skill);
        this.Player.SkillList.Learn(skill);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        return skill;
    }
}
