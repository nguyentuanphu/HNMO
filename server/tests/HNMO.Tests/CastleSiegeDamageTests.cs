// <copyright file="CastleSiegeDamageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that players of different sides do 40 % less damage to each other during the battle of the Castle Siege.
/// </summary>
[TestFixture]
public class CastleSiegeDamageTests
{
    /// <summary>A bonus which is much bigger than all other parts of the damage, so that the damage doesn't depend on chance.</summary>
    private const int FullDamage = 1_000_000;

    private const double Tolerance = FullDamage / 100.0;

    /// <summary>A hit of each side at the other one does 40 % less damage, also with a skill and by the pet of a player.</summary>
    /// <param name="attackerSide">The side of the attacker.</param>
    /// <param name="defenderSide">The side of the defender.</param>
    /// <param name="kind">What hits.</param>
    /// <returns>The task.</returns>
    [TestCase(CastleSiegeJoinSide.Attack1, CastleSiegeJoinSide.Defense, "weapon")]
    [TestCase(CastleSiegeJoinSide.Defense, CastleSiegeJoinSide.Attack1, "weapon")]
    [TestCase(CastleSiegeJoinSide.Attack1, CastleSiegeJoinSide.Attack2, "weapon")]
    [TestCase(CastleSiegeJoinSide.Attack1, CastleSiegeJoinSide.Defense, "skill")]
    [TestCase(CastleSiegeJoinSide.Defense, CastleSiegeJoinSide.Attack1, "skill")]
    [TestCase(CastleSiegeJoinSide.Attack1, CastleSiegeJoinSide.Defense, "pet")]
    public async Task SidesDoLessDamageToEachOtherAsync(CastleSiegeJoinSide attackerSide, CastleSiegeJoinSide defenderSide, string kind)
    {
        var siege = await Siege.CreateAsync().ConfigureAwait(false);
        var attacker = await siege.CreatePlayerAsync(1, attackerSide).ConfigureAwait(false);
        var defender = await siege.CreatePlayerAsync(2, defenderSide).ConfigureAwait(false);

        Assert.That(await HitAsync(attacker, defender, kind).ConfigureAwait(false), Is.EqualTo(FullDamage * 0.6).Within(Tolerance));
    }

    /// <summary>The damage stays when no battle runs, at another map, and for players without a side.</summary>
    /// <param name="situation">The situation.</param>
    /// <returns>The task.</returns>
    [TestCase("no battle")]
    [TestCase("other map")]
    [TestCase("no side")]
    public async Task OtherHitsKeepTheirDamageAsync(string situation)
    {
        var siege = await Siege.CreateAsync().ConfigureAwait(false);
        var attacker = await siege.CreatePlayerAsync(1, situation == "no side" ? CastleSiegeJoinSide.None : CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        var defender = await siege.CreatePlayerAsync(2, CastleSiegeJoinSide.Defense).ConfigureAwait(false);
        Assert.That(siege.Context.AreOnOpposingSides(attacker, defender), Is.EqualTo(situation != "no side"));
        if (situation == "no battle")
        {
            siege.Context.CurrentState = CastleSiegeState.Ready;
        }
        else if (situation == "other map")
        {
            attacker.SetCurrentMapSilently(siege.OtherMap);
            defender.SetCurrentMapSilently(siege.OtherMap);
        }
        else
        {
            // The attacker has no side.
        }

        Assert.That(await HitAsync(attacker, defender, "weapon").ConfigureAwait(false), Is.EqualTo(FullDamage).Within(Tolerance));
    }

    /// <summary>A hit at a player of the own side stays impossible.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnSideCannotBeHitAsync()
    {
        var siege = await Siege.CreateAsync().ConfigureAwait(false);
        var attacker = await siege.CreatePlayerAsync(1, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        var ally = await siege.CreatePlayerAsync(2, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);

        Assert.That(await ally.AttackByAsync(attacker, null, false).ConfigureAwait(false), Is.Null);
        Assert.That(await ally.AttackByAsync(attacker, CreateSkill(), false).ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// An existing server has saved settings without the number and gets the 40 %; the host's own number stays, and 0 switches it off.
    /// </summary>
    /// <param name="settings">The saved settings of the Castle Siege.</param>
    /// <param name="factor">The expected part of the damage.</param>
    /// <returns>The task.</returns>
    [TestCase("""{"GameServerId":0}""", 0.6)]
    [TestCase("""{"GameServerId":0,"OpposingSideDamageReductionPercent":40}""", 0.6)]
    [TestCase("""{"GameServerId":0,"OpposingSideDamageReductionPercent":25}""", 0.75)]
    [TestCase("""{"GameServerId":0,"OpposingSideDamageReductionPercent":0}""", 1.0)]
    [TestCase("""{"GameServerId":0,"OpposingSideDamageReductionPercent":200}""", 0.05)]
    [TestCase("""{"GameServerId":0,"OpposingSideDamageReductionPercent":-5}""", 1.0)]
    public async Task SavedSettingsDecideAsync(string settings, double factor)
    {
        var siege = await Siege.CreateAsync(settings).ConfigureAwait(false);
        var attacker = await siege.CreatePlayerAsync(1, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        var defender = await siege.CreatePlayerAsync(2, CastleSiegeJoinSide.Defense).ConfigureAwait(false);

        Assert.That(await HitAsync(attacker, defender, "weapon").ConfigureAwait(false), Is.EqualTo(FullDamage * factor).Within(Tolerance));
    }

    /// <summary>The number which the host switches off is saved, and still off when the settings are read again.</summary>
    [Test]
    public void SwitchedOffStaysOffAfterSaving()
    {
        var saved = new PlugInConfiguration();
        saved.SetConfiguration(new CastleSiegeServerConfiguration { OpposingSideDamageReductionPercent = 0 }, null);

        Assert.That(saved.GetConfiguration<CastleSiegeServerConfiguration>(null)!.OpposingSideDamageReductionPercent, Is.Zero);
    }

    /// <summary>
    /// The siege number of the general combat limits is the host's own one, so both don't add up. Without it, the 40 % apply.
    /// </summary>
    /// <param name="settings">The saved settings of the general limits.</param>
    /// <param name="factor">The expected part of the damage.</param>
    /// <returns>The task.</returns>
    [TestCase("""{"Enabled":true,"CastleSiegeDamageReductionPercent":20}""", 0.8)]
    [TestCase("""{"Enabled":true,"CastleSiegeDamageReductionPercent":0}""", 0.6)]
    [TestCase("""{"Enabled":false,"CastleSiegeDamageReductionPercent":20}""", 0.6)]
    public async Task NumberOfTheGeneralLimitsDoesNotAddUpAsync(string settings, double factor)
    {
        var siege = await Siege.CreateAsync(null, settings).ConfigureAwait(false);
        var attacker = await siege.CreatePlayerAsync(1, CastleSiegeJoinSide.Attack1).ConfigureAwait(false);
        var defender = await siege.CreatePlayerAsync(2, CastleSiegeJoinSide.Defense).ConfigureAwait(false);

        Assert.That(await HitAsync(attacker, defender, "weapon").ConfigureAwait(false), Is.EqualTo(FullDamage * factor).Within(Tolerance));
        Assert.That(CastleSiegePlugIn.GetDamageReductionBetweenSides(siege.GameContext), Is.EqualTo(factor == 0.6 ? 40 : 0), "What the public guide shows.");
    }

    /// <summary>A game without a siege shows no reduction.</summary>
    [Test]
    public void NoReductionWithoutASiege()
        => Assert.That(CastleSiegePlugIn.GetDamageReductionBetweenSides(GameContextTestHelper.CreateGameContext([])), Is.Zero);

    /// <summary>The setting has a name and a help text of its own in each language of the admin panel.</summary>
    [Test]
    public void TextsAreTranslated()
    {
        foreach (var suffix in new[] { "Name", "Description" })
        {
            var key = $"CastleSiegeServerConfiguration_OpposingSideDamageReductionPercent_{suffix}";
            var texts = new[] { "en", "de", "vi", "zh-CN" }.Select(language => PlugInResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(language))).ToList();
            Assert.That(texts, Is.All.Not.Null, key);
            Assert.That(texts, Is.Unique, key);
        }
    }

    /// <summary>Gets the total damage of a hit which lands (a missed hit is tried again).</summary>
    private static async Task<long> HitAsync(Player attacker, Player defender, string kind)
    {
        IAttacker source = kind == "pet" ? new AttackerSurrogate(attacker, attacker.Attributes!) : attacker;
        var skill = kind == "skill" ? CreateSkill() : null;
        for (var attempt = 0; attempt < 500; attempt++)
        {
            var hit = await source.CalculateDamageAsync(defender, skill, false).ConfigureAwait(false);
            if (hit.HealthDamage + hit.ShieldDamage > 0)
            {
                return hit.HealthDamage + hit.ShieldDamage;
            }
        }

        Assert.Fail("No hit landed in 500 tries.");
        return 0;
    }

    private static SkillEntry CreateSkill()
        => new() { Skill = new BasicModel.Skill { Number = 230, DamageType = DamageType.Wizardry, AttackDamage = 10 } };

    private sealed record Siege(IGameContext GameContext, CastleSiegeContext Context, GameMap Map, GameMap OtherMap)
    {
        public static async Task<Siege> CreateAsync(string? siegeSettings = null, string? limitSettings = null)
        {
            var plugIns = new List<PlugInConfiguration> { new() { TypeId = typeof(CastleSiegePlugIn).GUID, IsActive = true, CustomConfiguration = siegeSettings } };
            if (limitSettings is not null)
            {
                plugIns.Add(new PlugInConfiguration { TypeId = typeof(CombatLimitsPlugIn).GUID, IsActive = true, CustomConfiguration = limitSettings });
            }

            var gameContext = GameContextTestHelper.CreateGameContext(plugIns);
            var siegeMap = new BasicModel.GameMapDefinition { Number = 30, TerrainData = new byte[ushort.MaxValue + 3] };
            gameContext.Configuration.Maps.Add(siegeMap);
            var configuration = new BasicModel.CastleSiegeConfiguration { Enabled = true, CastleSiegeMapDefinition = siegeMap };
            configuration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Ready, DayOfWeek = DayOfWeek.Monday });
            configuration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Start, DayOfWeek = DayOfWeek.Tuesday });
            gameContext.Configuration.CastleSiegeConfiguration = configuration;

            var plugIn = gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<CastleSiegePlugIn>().Single();
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            var context = plugIn.GetContext(gameContext) ?? throw new InvalidOperationException("The context wasn't created.");
            context.CurrentState = CastleSiegeState.Start;
            return new Siege(
                gameContext,
                context,
                new GameMap(siegeMap, TimeSpan.FromMinutes(1), 8),
                new GameMap(gameContext.Configuration.Maps.First(), TimeSpan.FromMinutes(1), 8));
        }

        public async Task<Player> CreatePlayerAsync(uint guildId, CastleSiegeJoinSide side)
        {
            var player = await PlayerTestHelper.CreatePlayerAsync(this.GameContext).ConfigureAwait(false);
            player.SelectedCharacter!.Id = Guid.NewGuid();
            player.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.NormalMember);
            player.Attributes!.AddElement(new ConstantElement(FullDamage), Stats.FinalDamageBonus);
            player.SetCurrentMapSilently(this.Map);
            this.Context.PlayerJoinSides[player.SelectedCharacter.Id] = side;
            return player;
        }
    }
}
