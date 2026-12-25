// <copyright file="PetExperienceTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The experience of a trainable pet never gets negative.
/// </summary>
[TestFixture]
public class PetExperienceTest
{
    private const short DarkHorse = 4;
    private const short DarkRaven = 5;

    /// <summary>
    /// A raven whose durability is used up loses a tenth of its experience, but not its level; at level 0 there is no
    /// experience of the level to keep.
    /// </summary>
    /// <param name="level">The level of the pet.</param>
    /// <param name="experience">The experience before.</param>
    /// <param name="expected">The expected experience.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 0, 0)]
    [TestCase(0, 10, 9)]
    [TestCase(1, 21, 20)]
    [TestCase(1, 30, 27)]
    public async Task AUsedUpPetKeepsAValidExperienceAsync(byte level, int experience, int expected)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.HitsPerOneItemDurability = 100;
        var pet = await AddPetAsync(player, DarkRaven, level, experience).ConfigureAwait(false);

        await player.DecreaseRavenDurabilityAfterHitAsync(1_000_000).ConfigureAwait(false);

        Assert.That(pet.Durability, Is.EqualTo(0));
        Assert.That(pet.PetExperience, Is.EqualTo(expected));
    }

    /// <summary>A raven which waits for the leadership of its owner collects experience only up to the next level.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ARavenWithoutLeadershipWaitsBeforeTheNextLevelAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var pet = await AddPetAsync(player, DarkRaven, 1, 20).ConfigureAwait(false);
        var plugIn = new PetExperiencePlugIn();

        for (var i = 0; i < 3; i++)
        {
            await plugIn.PlayerGainedExperienceAsync(player, int.MaxValue, null!, false).ConfigureAwait(false);
            Assert.That(pet.Level, Is.EqualTo(1));
            Assert.That(pet.PetExperience, Is.EqualTo(40), "the experience of level 2");
        }
    }

    /// <summary>Experience which a waiting raven collected before stays, and doesn't overflow.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ARavenKeepsTheExperienceItAlreadyHasAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var pet = await AddPetAsync(player, DarkRaven, 1, int.MaxValue - 1).ConfigureAwait(false);

        await new PetExperiencePlugIn().PlayerGainedExperienceAsync(player, 1_000, null!, false).ConfigureAwait(false);

        Assert.That(pet.PetExperience, Is.EqualTo(int.MaxValue - 1));
    }

    /// <summary>A pet which was saved with a negative experience starts again at the experience of its level.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ANegativeExperienceStartsAtTheLevelAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var pet = await AddPetAsync(player, DarkHorse, 1, -500).ConfigureAwait(false);

        await new PetExperiencePlugIn().PlayerGainedExperienceAsync(player, 10, null!, false).ConfigureAwait(false);

        Assert.That(pet.Level, Is.EqualTo(1));
        Assert.That(pet.PetExperience, Is.EqualTo(22));
    }

    private static async ValueTask<Item> AddPetAsync(Player player, short number, byte level, int experience)
    {
        var pet = player.PersistenceContext.CreateNew<Item>();
        pet.Definition = new BasicModel.ItemDefinition { Group = 13, Number = number, Width = 1, Height = 1, MaximumItemLevel = 60, PetExperienceFormula = "level * 20" };
        pet.Level = level;
        pet.PetExperience = experience;
        pet.Durability = 1;
        var slot = number == DarkRaven ? InventoryConstants.RightHandSlot : InventoryConstants.PetSlot;
        Assert.That(await player.Inventory!.AddItemAsync(slot, pet).ConfigureAwait(false), Is.True);
        return pet;
    }
}
