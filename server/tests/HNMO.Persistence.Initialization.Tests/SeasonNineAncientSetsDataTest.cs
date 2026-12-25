// <copyright file="SeasonNineAncientSetsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Tests that <see cref="SeasonNineAncientSetsUpdatePlugIn"/> adds the ancient sets 50 to 63 as the Season 9 client
/// defines them, only on a Season 9 realm, and that two items without use don't drop there.
/// </summary>
[TestFixture]
internal class SeasonNineAncientSetsDataTest
{
    private IContext _context = null!;

    private GameConfiguration _gameConfiguration = null!;

    private int _setCountBefore;

    /// <summary>
    /// Creates a database and applies the updates of the Season 9 realm, the one of the sets twice.
    /// </summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task SetupAsync()
    {
        (this._context, this._gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(this._context, this._gameConfiguration).ConfigureAwait(false);

        // An older database, in which both items dropped:
        this.GetItem(12, 20).DropsFromMonsters = true;
        this.GetItem(15, 25).DropsFromMonsters = true;

        this._setCountBefore = this._gameConfiguration.ItemSetGroups.Count;
        var update = new SeasonNineAncientSetsUpdatePlugIn(() => true);
        Assert.That(update.RunsOnNewDatabase, Is.True);
        await update.ApplyUpdateAsync(this._context, this._gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(this._context, this._gameConfiguration).ConfigureAwait(false);
    }

    /// <summary>Disposes the context.</summary>
    [OneTimeTearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>Each set has the items, discriminators, stat bonuses and options of the client.</summary>
    /// <param name="name">The name of the set.</param>
    /// <param name="items">The items: group, number, discriminator and stat of the item bonus.</param>
    /// <param name="options">The options in their order.</param>
    [TestCase("Mahes", "6:12:1:Vitality 9:16:1:Vitality", "MaximumHealth=100 DefenseIgnoreChance=0.06 DefenseIncreaseWithEquippedShield=0.17")]
    [TestCase("Bes", "5:8:1:Energy 9:35:1:Vitality", "TotalEnergy=200 WizardryBaseDmgIncrease=1.09 SkillDamageBonus=80")]
    [TestCase("Serket", "7:36:1:Vitality 9:36:1:Vitality", "TotalAgility=40 DefenseBase=90 FinalDamageBonus=40")]
    [TestCase("Apis", "11:37:1:Vitality 13:13:2:Strength", "TotalStrength=60 CriticalDamageBonus=40 ExcellentDamageBonus=40")]
    [TestCase("Khons", "10:27:1:Vitality 11:27:1:Vitality", "MaximumHealth=200 CriticalDamageChance=0.03 ExcellentDamageChance=0.03")]
    [TestCase("Hapy", "8:41:1:Vitality 11:41:1:Vitality", "TotalAgility=10 DefenseIgnoreChance=0.01 DefenseBase=40")]
    [TestCase("Horus", "0:33:1:Strength 13:28:2:-", "MinimumPhysBaseDmg=80 SkillDamageBonus=60 DoubleDamageChance=0.04")]
    [TestCase("Bragi", "0:17:1:Strength 7:17:1:Vitality 8:17:1:Vitality 9:17:1:Vitality 11:17:1:Vitality", "TotalStrength=10 TotalStrength=20 TotalStrength=30 MaximumHealth=50 MinimumPhysBaseDmg=30 TwoHandedWeaponDamageIncrease=0.06 DoubleDamageChance=0.03 SkillDamageBonus=50")]
    [TestCase("Alvis", "5:9:1:Energy 8:18:1:Vitality 10:18:1:Vitality 11:18:1:Vitality 13:27:2:Vitality", "DoubleDamageChance=0.01 DoubleDamageChance=0.02 DoubleDamageChance=0.03 TotalEnergy=10 DefenseIgnoreChance=0.01 CriticalDamageChance=0.08 ExcellentDamageChance=0.08 DefenseIncreaseWithEquippedShield=0.08")]
    [TestCase("Frigg", "4:17:1:Agility 8:19:1:Vitality 9:19:1:Vitality 11:19:1:Vitality 13:26:2:Agility", "MinimumPhysBaseDmg=40 MaximumPhysBaseDmg=40 MinimumPhysBaseDmg=50 MaximumPhysBaseDmg=50 CriticalDamageChance=0.07 ExcellentDamageChance=0.07 MaximumHealth=50 DefenseBase=20")]
    [TestCase("Tyr", "0:31:1:Energy 9:20:1:Vitality 10:20:1:Vitality 11:20:1:Vitality 13:12:2:Energy", "TotalStrength=20 TotalAgility=20 TotalEnergy=20 TotalVitality=20 DoubleDamageChance=0.01 WizardryBaseDmgIncrease=1.01 TwoHandedWeaponDamageIncrease=0.06 ExcellentDamageChance=0.12")]
    [TestCase("Surt", "2:11:1:Strength 7:38:1:Vitality 8:38:1:Vitality 10:38:1:Vitality 11:38:1:Vitality", "DefenseIncreaseWithEquippedShield=0.02 DefenseBase=20 TotalStrength=30 MaximumHealth=70 SkillDamageBonus=40 CriticalDamageBonus=80 CriticalDamageChance=0.11 TotalEnergy=60")]
    [TestCase("Elune", "5:18:1:Energy 8:42:1:Vitality 9:42:1:Vitality 10:42:1:Vitality 13:8:2:Agility", "ExcellentDamageChance=0.08 ExcellentDamageChance=0.09 ExcellentDamageChance=0.1 DoubleDamageChance=0.12 SkillDamageBonus=80 DefenseBase=40 MaximumMana=200 WizardryBaseDmgIncrease=1.13")]
    [TestCase("Magni", "0:34:1:Strength 7:61:1:Agility 8:61:1:Strength 11:61:1:Agility 13:23:2:Agility", "MaximumPhysBaseDmg=5 MaximumPhysBaseDmg=10 MaximumPhysBaseDmg=15 MaximumHealth=100 DefenseBase=50 ExcellentDamageBonus=10 ExcellentDamageChance=0.08 FinalDamageBonus=60")]
    public void SetIsLikeInTheClient(string name, string items, string options)
    {
        var set = this._gameConfiguration.ItemSetGroups.Single(s => s.Name.ValueInNeutralLanguage == name);

        Assert.Multiple(() =>
        {
            Assert.That(string.Join(' ', set.Items.Select(i => $"{i.ItemDefinition!.Group}:{i.ItemDefinition.Number}:{i.AncientSetDiscriminator}:{GetBonusName(i.BonusOption)}")), Is.EqualTo(items));
            Assert.That(set.Items.Select(i => i.ItemDefinition!.PossibleItemSetGroups.Contains(set)), Is.All.True);
            Assert.That(set.AlwaysApplies, Is.False);
            Assert.That(set.MinimumItemCount, Is.EqualTo(2));
            var expected = options.Split(' ').Select(option => option.Split('=')).ToList();
            var actual = AncientSetAsserts.GetOptions(set);
            Assert.That(actual.Select(o => o.Attribute), Is.EqualTo(expected.Select(o => typeof(Stats).GetProperty(o[0])!.GetValue(null))));
            Assert.That(actual.Select(o => o.Value), Is.EqualTo(expected.Select(o => float.Parse(o[1], CultureInfo.InvariantCulture))).Within(0.0001f));
        });
    }

    /// <summary>The update adds each set once, and every item and discriminator still name one set.</summary>
    [Test]
    public void SetsAreAddedOnce()
    {
        Assert.That(this._gameConfiguration.ItemSetGroups, Has.Count.EqualTo(this._setCountBefore + 14));
        AncientSetAsserts.AssertUnique(this._gameConfiguration);
    }

    /// <summary>The web game names the set of every piece which this realm can give: its table has all of them.</summary>
    [Test]
    public void TheWebGameKnowsTheSetOfEveryPiece()
    {
        var file = System.IO.Path.Combine(GetFolder(), "..", "..", "..", "client", "web", "public", "data", "Season9", "item-tooltips.json");
        using var table = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
        var sets = table.RootElement.GetProperty("sets");
        var items = table.RootElement.GetProperty("items");
        Assert.Multiple(() =>
        {
            foreach (var piece in this._gameConfiguration.ItemSetGroups.SelectMany(s => s.Items).Where(i => i.AncientSetDiscriminator > 0))
            {
                var key = $"{piece.ItemDefinition!.Group}:{piece.ItemDefinition.Number}";
                var number = items.TryGetProperty(key, out var numbers) && numbers.GetArrayLength() >= piece.AncientSetDiscriminator
                    ? numbers[piece.AncientSetDiscriminator - 1].GetInt32()
                    : 0;
                var shown = sets.TryGetProperty(number.ToString(CultureInfo.InvariantCulture), out var set) ? set.GetProperty("name").GetString() : null;
                Assert.That(shown, Does.StartWith(piece.ItemSetGroup!.Name.ValueInNeutralLanguage!), $"{key} ({piece.AncientSetDiscriminator})");
            }
        });
    }

    /// <summary>Gem of Secret and Blind Parchment, which nothing uses, don't drop.</summary>
    [Test]
    public void UnusedItemsDoNotDrop()
    {
        Assert.Multiple(() =>
        {
            Assert.That(this.GetItem(12, 20).DropsFromMonsters, Is.False);
            Assert.That(this.GetItem(15, 25).DropsFromMonsters, Is.False);
            Assert.That(SeasonNineOnlyItemsCatalog.MiscItems.Single(i => i is { Group: 12, Number: 20 }).DropsFromMonsters, Is.False);
            Assert.That(SeasonNineOnlyItemsCatalog.MiscItems.Single(i => i is { Group: 15, Number: 25 }).DropsFromMonsters, Is.False);
        });
    }

    /// <summary>A Season 6.3 realm or the Arena, which share the key, get none of the sets.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherRealmsStayUnchangedAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var update = new SeasonNineAncientSetsUpdatePlugIn(() => false);
        var count = gameConfiguration.ItemSetGroups.Count;

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(update.RunsOnNewDatabase, Is.False);
        Assert.That(gameConfiguration.ItemSetGroups, Has.Count.EqualTo(count));
        Assert.That(gameConfiguration.ItemSetGroups.Any(s => s.Name.ValueInNeutralLanguage == "Mahes"), Is.False);
    }

    private static string GetFolder([System.Runtime.CompilerServices.CallerFilePath] string path = "") => System.IO.Path.GetDirectoryName(path)!;

    private static string GetBonusName(DataModel.Configuration.Items.IncreasableItemOption? option)
        => option?.PowerUpDefinition?.TargetAttribute?.Designation?.Replace("Total ", string.Empty) ?? "-";

    private DataModel.Configuration.Items.ItemDefinition GetItem(byte group, short number)
        => this._gameConfiguration.Items.Single(i => i.Group == group && i.Number == number);
}
