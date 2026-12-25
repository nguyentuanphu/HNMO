// <copyright file="LevelPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.UnlockCharacterClass;
using HNMO.GameLogic.Tests.Actions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what comes with experience and levels: classes, skills and the levels of pets.</summary>
[TestFixture]
internal sealed class LevelPlugInTests : ActionTestBase
{
    /// <summary>The class is unlocked with its level, once, and never for a bot.</summary>
    /// <param name="plugIn">The type of the plug-in.</param>
    /// <param name="number">The number of the class.</param>
    /// <param name="level">The lowest level.</param>
    /// <returns>The task.</returns>
    [TestCase(typeof(UnlockSummonerAtLevel1), 20, 1)]
    [TestCase(typeof(UnlockRageFighterAtLevel150), 24, 150)]
    [TestCase(typeof(UnlockMagicGladiatorAtLevel220), 12, 220)]
    [TestCase(typeof(UnlockDarkLordAtLevel250), 16, 250)]
    public async Task UnlockAsync(Type plugIn, int number, int level)
    {
        foreach (var other in new byte[] { 12, 16, 20, 24 })
        {
            this.World.Configuration.CharacterClasses.Add(new Model.CharacterClass { Id = Guid.NewGuid(), Number = other });
        }

        var unlock = (ICharacterLevelUpPlugIn)Activator.CreateInstance(plugIn)!;
        var account = this.Player.Account!;
        this.SetLevel(level - 1);
        await unlock.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        Assert.That(account.UnlockedCharacterClasses, Is.Empty);
        this.SetLevel(level);
        account.IsBot = true;
        await unlock.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        Assert.That(account.UnlockedCharacterClasses, Is.Empty);
        account.IsBot = false;
        await unlock.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        await unlock.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        Assert.That(account.UnlockedCharacterClasses.Select(x => (int)x.Number), Is.EqualTo(new[] { number }));
    }

    /// <summary>The default skills: three for each class.</summary>
    [Test]
    public void DefaultSkills()
    {
        var skills = ((LearnSkillsByLevelPlugInConfiguration)new LearnSkillsByLevelPlugIn().CreateDefaultConfig()).Skills.Select(x => ((int)x.SkillNumber, x.MinimumLevel)).ToList();
        Assert.That(skills, Has.Count.EqualTo(21));
        Assert.That(skills.Take(4), Is.EqualTo(new[] { (700, 80), (701, 150), (702, 220), (704, 80) }));
        Assert.That(skills[^1], Is.EqualTo((726, 220)));
    }

    /// <summary>A character learns the skills of its class up to its level, with a new level and when it comes into the world.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkillsAsync()
    {
        foreach (var (number, isOwn) in new (short, bool)[] { (700, true), (701, true), (702, true), (704, false) })
        {
            var skill = new Model.Skill { Id = Guid.NewGuid(), Number = number };
            if (isOwn)
            {
                skill.QualifiedCharacters.Add(this.World.Class);
            }

            this.World.Configuration.Skills.Add(skill);
        }

        var plugIn = new LearnSkillsByLevelPlugIn();
        this.SetLevel(79);
        await plugIn.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter!.LearnedSkills, Is.Empty);
        this.SetLevel(80);
        await plugIn.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        await plugIn.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.GetSkills(), Is.EqualTo(new[] { 700 }));
        this.SetLevel(219);
        await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.Dead, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(this.GetSkills(), Is.EqualTo(new[] { 700 }));
        await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(this.GetSkills(), Is.EqualTo(new[] { 700, 701 }));
        Assert.That(() => this.Views.TakeLog(), Is.SupersetOf(new[] { "skill +700", "skill +701" }).After(1000));
    }

    /// <summary>What a pet needs for a level.</summary>
    /// <param name="level">The level.</param>
    /// <param name="experience">The experience.</param>
    [TestCase(-1, 4_294_967_295)]
    [TestCase(0, 4_294_967_295)]
    [TestCase(1, 1_100)]
    [TestCase(2, 9_600)]
    [TestCase(10, 2_000_000)]
    [TestCase(25, 54_687_500)]
    [TestCase(50, 750_000_000)]
    [TestCase(51, 4_294_967_295)]
    public void PetLevel(int level, long experience)
    {
        Assert.That(PetLevels.GetNeededExperience(Pet(5), level), Is.EqualTo(experience));
        Assert.That(PetLevels.GetNeededExperience(new Model.ItemDefinition { MaximumItemLevel = 50 }, level), Is.EqualTo(4_294_967_295));
    }

    /// <summary>One pet gets a fifth, two get a tenth each, always rounded down.</summary>
    /// <param name="experience">The experience of the player.</param>
    /// <param name="alone">The share of a single pet.</param>
    /// <param name="both">The share of each of two.</param>
    [TestCase(4, 0, 0)]
    [TestCase(9, 1, 0)]
    [TestCase(10, 2, 1)]
    [TestCase(1004, 200, 100)]
    [TestCase(1019, 203, 101)]
    public void PetShare(int experience, int alone, int both)
        => Assert.That((PetLevels.GetShare(experience, 0), PetLevels.GetShare(experience, 1), PetLevels.GetShare(experience, 2)), Is.EqualTo((0, alone, both)));

    /// <summary>The horse and the raven get experience, and both rise. The client is told each level.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PetsAsync()
    {
        this.Player.Attributes!.AddElement(new AttributeSystem.SimpleElement(200, AttributeSystem.AggregateType.AddRaw), Stats.TotalLeadership);
        var horse = await this.WearAsync(4, InventoryConstants.PetSlot).ConfigureAwait(false);
        var raven = await this.WearAsync(5, InventoryConstants.RightHandSlot).ConfigureAwait(false);
        this.Views.TakeLog();
        await new PetExperiencePlugIn().PlayerGainedExperienceAsync(this.Player, 96_000, null).ConfigureAwait(false);
        Assert.That((horse.PetExperience, horse.Level, raven.PetExperience, raven.Level), Is.EqualTo((9_600, 2, 9_600, 1)), "The raven needs 215 leadership for its second level.");
        Assert.That((this.Player.Attributes[Stats.HorseLevel], this.Player.Attributes[Stats.RavenLevel]), Is.EqualTo((2f, 1f)));
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("pet", StringComparison.Ordinal)), Is.EqualTo(new[] { "pet 8 +2 InventoryPetSlot", "pet 8 +2 InventoryPetSlot", "pet 1 +1 InventoryPetSlot" }));
    }

    /// <summary>A pet with its last bit of health still learns.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WeakPetAsync()
    {
        var horse = await this.WearAsync(4, InventoryConstants.PetSlot).ConfigureAwait(false);
        horse.Durability = 1;
        await new PetExperiencePlugIn().PlayerGainedExperienceAsync(this.Player, 100, null).ConfigureAwait(false);
        Assert.That((horse.PetExperience, horse.Level), Is.EqualTo((20, 0)));
    }

    /// <summary>Only a whole pet below its highest level learns; then the other one gets the whole share.</summary>
    /// <param name="durability">The health of the raven.</param>
    /// <param name="level">The level of the raven.</param>
    /// <param name="isTrainable">Whether the raven can learn at all.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 1, true)]
    [TestCase(255, 50, true)]
    [TestCase(255, 1, false)]
    public async Task OnePetAsync(int durability, byte level, bool isTrainable)
    {
        var horse = await this.WearAsync(4, InventoryConstants.PetSlot).ConfigureAwait(false);
        var raven = await this.WearAsync(5, InventoryConstants.RightHandSlot).ConfigureAwait(false);
        (raven.Durability, raven.Level) = (durability, level);
        raven.Definition!.PetExperienceFormula = isTrainable ? "level" : null;
        await new PetExperiencePlugIn().PlayerGainedExperienceAsync(this.Player, 100, null).ConfigureAwait(false);
        Assert.That((horse.PetExperience, raven.PetExperience), Is.EqualTo((20, 0)));
        horse.PetExperience = int.MaxValue - 1;
        horse.Level = 49;
        await new PetExperiencePlugIn().PlayerGainedExperienceAsync(this.Player, 100, null).ConfigureAwait(false);
        Assert.That((horse.PetExperience, horse.Level), Is.EqualTo((int.MaxValue, 50)));
    }

    private static Model.ItemDefinition Pet(short number) => new()
    {
        Id = Guid.NewGuid(), Group = 13, Number = number, Width = 1, Height = 1, Durability = 255, MaximumItemLevel = 50, PetExperienceFormula = "level",
    };

    private async Task<Item> WearAsync(short number, byte slot)
    {
        var item = new Model.Item { Id = Guid.NewGuid(), Definition = Pet(number), Durability = 255 };
        item.Definition.ItemSlot = new Model.ItemSlotType { Id = Guid.NewGuid() };
        item.Definition.ItemSlot.ItemSlots.Add(slot);
        Assert.That(await this.Player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private int[] GetSkills() => [.. this.Player.SelectedCharacter!.LearnedSkills.Select(x => (int)x.Skill!.Number)];

    private void SetLevel(int level) => this.Player.Attributes!.AddElement(new AttributeSystem.SimpleElement(level - this.Player.Attributes[Stats.Level], AttributeSystem.AggregateType.AddRaw), Stats.Level);
}
