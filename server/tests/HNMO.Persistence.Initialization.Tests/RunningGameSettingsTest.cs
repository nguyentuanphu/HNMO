// <copyright file="RunningGameSettingsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Settings which are saved while the game runs reach the objects of the running game, and saving one object doesn't take
/// away what belongs to it.
/// </summary>
[TestFixture]
public class RunningGameSettingsTest
{
    /// <summary>
    /// Every type of the configuration is found by <see cref="GameConfigurationHelper"/>. A new type which was forgotten there
    /// fails here: its changes wouldn't reach the running game before a restart.
    /// </summary>
    [Test]
    public void EveryTypeOfTheConfigurationIsFound()
    {
        var types = ConfigurationParts.GetTypes();
        Assert.That(types, Has.Count.GreaterThan(50));
        Assert.That(types.Where(type => !GameConfigurationHelper.CanFind(type)).Select(type => type.Name), Is.Empty);
    }

    /// <summary>
    /// With the data of a season, each part of the configuration is found in it, and keeps its references when its own values are assigned.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <returns>A task.</returns>
    [TestCase("6.3")]
    [TestCase("Classic")]
    public async Task PartsAreFoundAndKeepTheirReferencesAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        if (season == "Classic")
        {
            await new Version097d.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
        else
        {
            await new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }

        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var known = ConfigurationParts.GetTypes().ToHashSet();
        var parts = ConfigurationParts.Of(configuration);
        var lost = new HashSet<string>();
        var found = known.ToDictionary(
            type => type,
            type => configuration.GetObjectsOf(type).ToHashSet(ReferenceEqualityComparer.Instance));
        foreach (var part in parts)
        {
            var type = ConfigurationParts.GetModelType(part)!;
            if (!found[type].Contains(part))
            {
                lost.Add($"{type.Name} isn't found");
            }

            if (part is not IAssignable assignable)
            {
                continue;
            }

            var references = type.GetProperties()
                .Where(property => property is { CanWrite: true, PropertyType.IsValueType: false } && property.GetMethod!.IsVirtual && property.GetIndexParameters().Length == 0 && property.PropertyType != typeof(string))
                .Select(property => (Property: property, Value: property.GetValue(part)))
                .Where(reference => reference.Value is not (null or IEnumerable))
                .ToList();
            assignable.AssignValuesOf(part, configuration);
            foreach (var (property, value) in references)
            {
                if (!ReferenceEquals(property.GetValue(part), value))
                {
                    lost.Add($"{type.Name}.{property.Name} is lost");
                }
            }
        }

        Assert.That(parts, Has.Count.GreaterThan(5000));
        Assert.That(lost, Is.Empty);
    }

    /// <summary>
    /// A part which another object got new is copied, because the running game doesn't have it yet.
    /// </summary>
    [Test]
    public void NewPartOfAnObjectIsCopied()
    {
        var configuration = new Persistence.BasicModel.GameConfiguration();
        var running = new Persistence.BasicModel.Skill { Id = Guid.NewGuid() };
        configuration.Skills.Add(running);
        var saved = new Persistence.BasicModel.Skill
        {
            Id = running.Id,
            AreaSkillSettings = new Persistence.BasicModel.AreaSkillSettings { Id = Guid.NewGuid(), MaximumNumberOfHitsPerAttack = 7 },
        };

        running.AssignValuesOf(saved, configuration);
        Assert.That(running.AreaSkillSettings, Is.Not.Null.And.Not.SameAs(saved.AreaSkillSettings));
        Assert.That(running.AreaSkillSettings!.MaximumNumberOfHitsPerAttack, Is.EqualTo(7));

        saved.AreaSkillSettings = null;
        running.AssignValuesOf(saved, configuration);
        Assert.That(running.AreaSkillSettings, Is.Null);
    }
}
