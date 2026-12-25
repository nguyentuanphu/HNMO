// <copyright file="PowerUpElementTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The elements of a skill cast follow the player's attributes while the effect is active, and are gone afterwards.
/// </summary>
[TestFixture]
public class PowerUpElementTest
{
    /// <summary>
    /// A duration or chance is read once per cast: nothing of it may stay at a player who stays logged in for days.
    /// </summary>
    [Test]
    public async ValueTask NothingStaysAfterACastAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var definition = Definition();
        var references = Cast(player, definition);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.That(references.Count(r => r.IsAlive), Is.EqualTo(0));
        GC.KeepAlive(player);

        // The definition belongs to the game's configuration, which lives as long as the server.
        GC.KeepAlive(definition);
    }

    /// <summary>
    /// While the effect is active, its strength follows the player's attributes; the maximum stays respected.
    /// </summary>
    [Test]
    public async ValueTask AnActiveEffectFollowsTheAttributesAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var attributes = player.Attributes!;
        attributes[Stats.BaseEnergy] = 100;
        var before = attributes[Stats.DefenseBase];
        var element = attributes.CreateElement(Definition(maximum: 60), Stats.DefenseBase);
        Assert.That(element.Value, Is.EqualTo(15), "5 + 100 / 10");
        Assert.That(element.AggregateType, Is.EqualTo(AggregateType.AddRaw));

        attributes.AddElement(element, Stats.DefenseBase);
        Assert.That(attributes[Stats.DefenseBase] - before, Is.EqualTo(15).Within(0.01));
        attributes[Stats.BaseEnergy] = 200;
        Assert.That(attributes[Stats.DefenseBase] - before, Is.EqualTo(25).Within(0.01));
        attributes[Stats.BaseEnergy] = 2000;
        Assert.That(attributes[Stats.DefenseBase] - before, Is.EqualTo(60).Within(0.01), "the maximum");

        attributes.RemoveElement(element, Stats.DefenseBase);
        Assert.That(attributes[Stats.DefenseBase], Is.EqualTo(before).Within(0.01));
        attributes[Stats.BaseEnergy] = 100;
        Assert.That(element.Value, Is.EqualTo(15), "still right after the effect");
    }

    /// <summary>
    /// Every skill with an effect is cast many times with the data of a season; the number of listeners at the player's
    /// attributes and at the values of the configuration stays the same.
    /// </summary>
    /// <param name="season">The season whose data is used.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async ValueTask ManyCastsOfEverySkillLeaveNothingAsync(string season)
    {
        var configuration = await CreateConfigurationAsync(season).ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var skills = configuration.Skills.Where(s => s.MagicEffectDef is { Duration: not null, PowerUpDefinitions.Count: > 0 }).ToList();
        Assert.That(skills, Has.Count.GreaterThan(5));
        Assert.That(skills.Any(s => s.MagicEffectDef!.PowerUpDefinitions.Any(p => p.Boost!.RelatedValues.Any())), "some depend on the player");

        await CastAllAsync().ConfigureAwait(false);
        var afterFirst = CountListeners(player, configuration);
        for (var i = 0; i < 25; i++)
        {
            await CastAllAsync().ConfigureAwait(false);
        }

        Assert.That(CountListeners(player, configuration), Is.EqualTo(afterFirst));

        async ValueTask CastAllAsync()
        {
            foreach (var skill in skills)
            {
                var entry = new SkillEntry { Skill = skill };
                if (skill.MagicEffectDef!.PowerUpDefinitions.All(p => Stats.IntervalRegenerationAttributes.Any(r => r.CurrentAttribute == p.TargetAttribute)))
                {
                    await player.ApplyRegenerationAsync(player, entry).ConfigureAwait(false);
                    continue;
                }

                player.CreateMagicEffectPowerUp(entry);
                Assert.That(entry.PowerUpDuration!.Value + entry.PowerUpChance!.Value, Is.GreaterThan(0), skill.Name.ToString());
                foreach (var (target, element) in entry.PowerUps!)
                {
                    player.Attributes!.AddElement(element, target);
                    _ = player.Attributes[target];
                }

                foreach (var (target, element) in entry.PowerUps!)
                {
                    player.Attributes!.RemoveElement(element, target);
                }

                // The skill list releases it when the character leaves.
                (entry.Attributes as IDisposable)?.Dispose();
            }
        }
    }

    private static int CountListeners(Player player, GameConfiguration configuration)
    {
        var values = configuration.MagicEffects
            .SelectMany(e => e.PowerUpDefinitions.Concat(e.PowerUpDefinitionsPvp).Select(p => p.Boost).Append(e.Duration).Append(e.DurationPvp).Append(e.Chance).Append(e.ChancePvp))
            .Where(v => v is not null)
            .Select(v => (object)v!.ConstantValue);
        var attributes = ((System.Collections.IDictionary)typeof(AttributeSystem).GetField("_attributes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player.Attributes)!).Values.Cast<object>();
        return values.Concat(attributes).Where(o => o is not null).Distinct(ReferenceEqualityComparer.Instance).Sum(o => ListenersOf(o!));
    }

    private static int ListenersOf(object element)
    {
        for (var type = element.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetField(nameof(IElement.ValueChanged), BindingFlags.Instance | BindingFlags.NonPublic) is { } field)
            {
                return ((EventHandler?)field.GetValue(element))?.GetInvocationList().Length ?? 0;
            }
        }

        throw new InvalidOperationException($"{element.GetType()} has no field for its listeners.");
    }

    private static async ValueTask<GameConfiguration> CreateConfigurationAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = season == "classic"
            ? new Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (season == "s9")
        {
            // The updates which change skills and effects in Season 9. The Arena has the skills of Season 6.3.
            await new SeasonNineSystemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new SeasonNineMasterTreeUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        return configuration;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> Cast(Player player, PowerUpDefinitionValue definition)
    {
        var result = new List<WeakReference>();
        for (var i = 0; i < 20; i++)
        {
            var duration = player.Attributes!.CreateDurationElement(definition);
            Assert.That(duration.Value, Is.GreaterThan(5));
            var strength = new CombinedElement(player.Attributes!.CreateElement(definition, Stats.DefenseBase), new ConstantElement(1));
            player.Attributes!.AddElement(strength, Stats.DefenseBase);
            Assert.That(player.Attributes![Stats.DefenseBase], Is.GreaterThan(5));
            player.Attributes!.RemoveElement(strength, Stats.DefenseBase);
            result.Add(new WeakReference(duration));
            result.Add(new WeakReference(strength));
        }

        return result;
    }

    private static PowerUpDefinitionValue Definition(float? maximum = null)
    {
        var definition = new Persistence.BasicModel.PowerUpDefinitionValue { MaximumValue = maximum };
        definition.ConstantValue.Value = 5;
        definition.ConstantValue.AggregateType = AggregateType.AddRaw;
        definition.RelatedValues.Add(new Persistence.BasicModel.AttributeRelationship { InputAttribute = Stats.BaseEnergy, InputOperand = 0.1f, InputOperator = InputOperator.Multiply });
        return definition;
    }
}
