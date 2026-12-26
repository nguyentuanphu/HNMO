// <copyright file="GladiatorsHonorTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests Gladiator's Honor: its effect only works in Vulcanus, and existing servers get it by an update.
/// </summary>
[TestFixture]
public class GladiatorsHonorTest
{
    private const short EffectNumber = 103;
    private const int PackageNumber = 2225;
    private const short Vulcanus = 63;
    private const short Lorencia = 0;

    /// <summary>
    /// The effect raises the normal experience and the item drops by 20 % while the character is in Vulcanus, also when
    /// the character comes and goes while it runs. The master experience stays as it is, and a seal works with it.
    /// </summary>
    [Test]
    public async Task WorksOnlyInVulcanusAsync()
    {
        var (context, configuration) = await CreateConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var attributes = new AttributeSystem([], [], []);
        attributes.AddElement(new ConstantElement(1), Stats.ExperienceRate);
        attributes.AddElement(new ConstantElement(1), Stats.MasterExperienceRate);
        using var mapPowerUps = new MapPowerUps();
        mapPowerUps.Apply(Map(configuration, Lorencia), attributes);

        AddEffect(EffectNumber);
        AssertRates(1f, 0f);

        mapPowerUps.Apply(Map(configuration, Vulcanus), attributes);
        AssertRates(1.2f, 0.2f);

        AddEffect(0x1D); // Seal of Ascension
        AssertRates(1.2f * 1.5f, 0.2f);

        mapPowerUps.Apply(Map(configuration, Lorencia), attributes);
        AssertRates(1.5f, 0f);

        void AddEffect(short number)
        {
            foreach (var powerUp in configuration.MagicEffects.Single(effect => effect.Number == number).PowerUpDefinitions)
            {
                attributes.AddElement(attributes.CreateElement(powerUp), powerUp.TargetAttribute!);
            }
        }

        void AssertRates(float experience, float drops)
        {
            Assert.That(attributes[Stats.ExperienceRate], Is.EqualTo(experience).Within(0.001f));
            Assert.That(attributes[Stats.BonusItemDropRate], Is.EqualTo(drops).Within(0.001f));
            Assert.That(attributes[Stats.MasterExperienceRate], Is.EqualTo(1f));
            Assert.That(attributes[Stats.BonusExperienceRate], Is.Zero);
        }
    }

    /// <summary>
    /// A new server sells it for one hour. An existing server gets the item, the effect, the mark of the map and the
    /// package by the update, which is off until the host turns it on. Applying it twice adds nothing, and what the
    /// host changed since then stays.
    /// </summary>
    [Test]
    public async Task ExistingServersGetItOnceAsync()
    {
        var (context, configuration) = await CreateConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var shop = configuration.CashShopConfiguration!;
        var package = shop.Packages.Single(p => p.PackageSequence == PackageNumber);
        Assert.That(package.IsForSale, Is.True);
        Assert.That(package.Products.Single().Duration, Is.EqualTo(TimeSpan.FromHours(1)));

        // The state of a server from before. Its host deleted the Elixir of Strength.
        configuration.Items.Remove(configuration.Items.Single(IsElixirOfStrength));
        shop.Packages.Remove(package);
        configuration.Items.Remove(configuration.Items.Single(IsGladiatorsHonor));
        configuration.MagicEffects.Remove(configuration.MagicEffects.Single(effect => effect.Number == EffectNumber));
        Map(configuration, Vulcanus).CharacterPowerUpDefinitions.Clear();
        configuration.Attributes.Remove(configuration.Attributes.Single(a => a.Id == Stats.IsInVulcanus.Id));

        var update = new AddGladiatorsHonorUpdatePlugIn();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        package = shop.Packages.Single(p => p.PackageSequence == PackageNumber);
        var product = package.Products.Single();
        Assert.That(package.IsForSale, Is.False);
        Assert.That(product.ItemDefinition, Is.SameAs(configuration.Items.Single(IsGladiatorsHonor)));
        Assert.That(product.ItemDefinition!.IsTradable, Is.False);
        package.IsForSale = true;
        product.Price = 777;

        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(shop.Packages.Count(p => p.PackageSequence == PackageNumber), Is.EqualTo(1));
        Assert.That((package.IsForSale, product.Price), Is.EqualTo((true, 777)));
        Assert.That(configuration.Items.Count(IsGladiatorsHonor), Is.EqualTo(1));
        Assert.That(configuration.Items.Any(IsElixirOfStrength), Is.False);
        Assert.That(configuration.MagicEffects.Count(effect => effect.Number == EffectNumber), Is.EqualTo(1));
        Assert.That(Map(configuration, Vulcanus).CharacterPowerUpDefinitions, Has.Count.EqualTo(1));
        Assert.That(configuration.Attributes.Count(a => a.Id == Stats.IsInVulcanus.Id), Is.EqualTo(1));
    }

    /// <summary>
    /// The item is only sold in the cash shop: no monster and no box drops it.
    /// </summary>
    [Test]
    public async Task NothingDropsItAsync()
    {
        var (context, configuration) = await CreateConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var item = configuration.Items.Single(IsGladiatorsHonor);

        Assert.That(item.DropsFromMonsters, Is.False);
        Assert.That(configuration.DropItemGroups.Where(group => group.PossibleItems.Contains(item)), Is.Empty);
        Assert.That(configuration.Items.SelectMany(i => i.DropItems).Where(group => group.PossibleItems.Contains(item)), Is.Empty);
    }

    /// <summary>
    /// Season 6.3, Season 9 and the Arena create their data from the same version, so all three have the item, its
    /// effect and its package. Classic is created from the same data, but the item and Vulcanus are switched off there, and
    /// the package is removed.
    /// </summary>
    [Test]
    public async Task ClassicCannotUseItAsync()
    {
        var (context, configuration) = await CreateConfigurationAsync().ConfigureAwait(false);
        using var first = context;
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.Version097d.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var second = contextProvider.CreateNewContext();
        var classic = (await second.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        Assert.That(Describe(configuration), Is.EqualTo((1, 1, true)));
        Assert.That(Describe(classic), Is.EqualTo((0, 0, false)));
        Assert.That(configuration.MagicEffects.Count(effect => effect.Number == EffectNumber), Is.EqualTo(1));
        Assert.That(new AddGladiatorsHonorUpdatePlugIn().DataInitializationKey, Is.Not.EqualTo(HNMO.Persistence.Initialization.Version097d.DataInitialization.Id));

        static (int ActiveItems, int Packages, bool IsVulcanusActive) Describe(GameConfiguration data) => (
            data.Items.Count(item => item.IsActive && IsGladiatorsHonor(item)),
            data.CashShopConfiguration?.Packages.Count(package => package.PackageSequence == PackageNumber) ?? 0,
            data.Maps.Any(map => map.IsActive && map.Number == Vulcanus));
    }

    private static bool IsGladiatorsHonor(HNMO.DataModel.Configuration.Items.ItemDefinition item) => item is { Group: 13, Number: 95 };

    private static bool IsElixirOfStrength(HNMO.DataModel.Configuration.Items.ItemDefinition item) => item is { Group: 14, Number: 78 };

    private static GameMapDefinition Map(GameConfiguration configuration, short number) => configuration.Maps.First(map => map.Number == number);

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateConfigurationAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var context = contextProvider.CreateNewContext();
        return (context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First());
    }
}
