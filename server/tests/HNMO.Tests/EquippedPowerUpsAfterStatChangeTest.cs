// <copyright file="EquippedPowerUpsAfterStatChangeTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Worn items lose their power when a reset takes the stats which they need. They get it back as soon as the character
/// fulfills the requirements again, without taking them off or entering the game again.
/// Requires <c>HNMO_TEST_POSTGRES</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class EquippedPowerUpsAfterStatChangeTest : PlayerPostgreSqlTestBase
{
    /// <summary>
    /// After a reset, the worn weapon works again once the points are spent.
    /// </summary>
    [Test]
    public async Task WeaponWorksAgainWhenPointsAreSpentAsync()
    {
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var weapon = await this.WearWeaponAsync(player).ConfigureAwait(false);
        var strength = player.Attributes![Stats.BaseStrength];
        var damage = player.Attributes[Stats.MaximumPhysBaseDmg];
        var baseStrength = player.SelectedCharacter!.CharacterClass!.GetStatAttribute(Stats.BaseStrength)!.BaseValue;

        player.Attributes[Stats.BaseStrength] = baseStrength;
        player.SelectedCharacter.LevelUpPoints = (int)(strength - baseStrength);
        player.Inventory!.AsInventoryStorage!.RefreshEquippedPowerUps();
        Assert.That(player.Attributes.ItemPowerUps.ContainsKey(weapon), Is.False, "the weapon needs more strength");

        await new IncreaseStatsAction().IncreaseStatsAsync(player, Stats.BaseStrength, (ushort)player.SelectedCharacter.LevelUpPoints).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(strength));
            Assert.That(player.Attributes.ItemPowerUps.ContainsKey(weapon), Is.True, "power-ups of the weapon");
            Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(damage));
        });
    }

    /// <summary>
    /// After a reset, the worn weapon works again once the character has the level again.
    /// </summary>
    [Test]
    public async Task WeaponWorksAgainWhenLevelIsReachedAsync()
    {
        var player = await this.LoadAsync("test1").ConfigureAwait(false);
        var weapon = await this.WearWeaponAsync(player, true).ConfigureAwait(false);
        var level = (int)player.Attributes![Stats.Level];

        player.Attributes[Stats.Level] = level - 1;
        player.SelectedCharacter!.Experience = player.GameContext.ExperienceTable[level] - 1;
        player.Inventory!.AsInventoryStorage!.RefreshEquippedPowerUps();
        Assert.That(player.Attributes.ItemPowerUps.ContainsKey(weapon), Is.False, "the weapon needs a higher level");

        await player.AddExperienceAsync(10_000, null).ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.Level], Is.EqualTo(level));

        Assert.That(player.Attributes.ItemPowerUps.ContainsKey(weapon), Is.True, "power-ups of the weapon");
    }

    /// <summary>
    /// The worn weapon keeps its power when the character enters the game again and worn ancient items give the missing strength.
    /// </summary>
    [Test]
    public async Task WeaponWorksAfterEnteringWithStrengthOfAnAncientSetAsync()
    {
        var player = await this.LoadAsync("test2").ConfigureAwait(false);
        var characterClass = player.SelectedCharacter!.CharacterClass!;
        var set = this.Configuration.ItemSetGroups.First(g => g.Options?.PossibleOptions.OrderBy(o => o.Number).FirstOrDefault()?.PowerUpDefinition is { } first
            && first.TargetAttribute == Stats.TotalStrength && first.Boost?.ConstantValue.AggregateType == AggregateType.AddRaw
            && Pieces(g).Count() >= 2);
        player.Attributes![Stats.BaseStrength] = 1000;
        player.Attributes[Stats.BaseAgility] = 1000;
        foreach (var piece in Pieces(set).Take(2))
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = piece.ItemDefinition;
            item.Durability = 50;
            item.ItemSetGroups.Add(piece);
            Assert.That(await player.Inventory!.AddItemAsync((byte)piece.ItemDefinition!.ItemSlot!.ItemSlots.First(), item).ConfigureAwait(false), Is.True);
        }

        var weapon = await this.WearWeaponAsync(player).ConfigureAwait(false);
        player.Attributes[Stats.BaseStrength] -= player.Attributes[Stats.TotalStrength] - player.Attributes[Stats.BaseStrength];
        Assert.That(player.CompliesRequirements(weapon), Is.True, "with the strength of the set");

        // Like for a character which just enters the game: nothing gives power yet.
        foreach (var powerUp in player.Attributes.ItemPowerUps.Values.SelectMany(p => p).Concat(player.Attributes.ItemSetPowerUps!).ToList())
        {
            powerUp.Dispose();
        }

        player.Attributes.ItemPowerUps.Clear();
        player.Attributes.ItemSetPowerUps = null;
        Assert.That(player.CompliesRequirements(weapon), Is.False, "without the strength of the set");

        _ = new InventoryStorage(player, player.GameContext);

        Assert.That(player.Attributes.ItemPowerUps.ContainsKey(weapon), Is.True, "power-ups of the weapon");

        IEnumerable<ItemOfItemSet> Pieces(ItemSetGroup group) => group.Items.Where(i => i.ItemDefinition is { Group: >= 7 and <= 11 } definition && definition.QualifiedCharacters.Contains(characterClass));
    }

    /// <inheritdoc />
    protected override async Task CreateInitialDataAsync()
        => await new Persistence.Initialization.VersionSeasonSix.DataInitialization(this.ContextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

    /// <summary>Wears a weapon whose requirements are fulfilled exactly.</summary>
    private async Task<Item> WearWeaponAsync(Player player, bool needsLevel = false)
    {
        var characterClass = player.SelectedCharacter!.CharacterClass!;
        var weapon = player.PersistenceContext.CreateNew<Item>();
        weapon.Definition = this.Configuration.Items.Where(d => (d.Group == 0 || (needsLevel && d.Group <= 12)) && d.ItemSlot is not null && d.QualifiedCharacters.Contains(characterClass)
                && d.Requirements.Any(r => r.Attribute == Stats.Level && r.MinimumValue >= 100) == needsLevel)
            .OrderBy(d => needsLevel ? d.Requirements.First(r => r.Attribute == Stats.Level).MinimumValue : -d.DropLevel).First();
        weapon.Durability = weapon.Definition.Durability;
        foreach (var (attribute, value) in weapon.GetRequirements(this.Configuration))
        {
            if (attribute == Stats.TotalStrength)
            {
                player.Attributes![Stats.BaseStrength] = value;
            }
            else if (attribute == Stats.TotalAgility)
            {
                player.Attributes![Stats.BaseAgility] = value;
            }
            else if (attribute == Stats.Level)
            {
                player.Attributes![Stats.Level] = value;
            }
        }

        Assert.That(player.CompliesRequirements(weapon), Is.True);
        Assert.That(await player.Inventory!.AddItemAsync((byte)weapon.Definition.ItemSlot!.ItemSlots.First(), weapon).ConfigureAwait(false), Is.True);
        Assert.That(player.Attributes!.ItemPowerUps.ContainsKey(weapon), Is.True);
        return weapon;
    }
}
