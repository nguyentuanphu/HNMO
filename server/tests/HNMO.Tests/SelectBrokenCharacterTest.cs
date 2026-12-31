// <copyright file="SelectBrokenCharacterTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.Network.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Whoever selects a character gets an answer: it enters the world, or the connection ends. Without one, the client
/// waits until it gives up, and every further try with this character has no answer either.
/// </summary>
[TestFixture]
public class SelectBrokenCharacterTest
{
    /// <summary>What is wrong with the saved character.</summary>
    public enum Fault
    {
        /// <summary>Nothing.</summary>
        None,

        /// <summary>It died and the connection ended.</summary>
        NoHealth,

        /// <summary>The health isn't a number.</summary>
        HealthIsNoNumber,

        /// <summary>It has no map, and its class has no home map.</summary>
        NoMap,

        /// <summary>It stands outside of the walkable part.</summary>
        WrongPlace,

        /// <summary>It learned a skill which was deleted.</summary>
        DeletedSkill,

        /// <summary>It learned the same skill twice.</summary>
        SkillTwice,

        /// <summary>It wears an item whose definition was deleted.</summary>
        DeletedItemWorn,

        /// <summary>It has an item in the bag whose definition was deleted.</summary>
        DeletedItemInBag,

        /// <summary>Two items are at the same place.</summary>
        TwoItemsAtOnePlace,

        /// <summary>The item is at a place which doesn't exist.</summary>
        ItemAtWrongPlace,

        /// <summary>It has no bag.</summary>
        NoBag,

        /// <summary>The state of the killer is unknown.</summary>
        UnknownKillerState,

        /// <summary>The level is below the first one.</summary>
        LevelBelowFirst,

        /// <summary>The level is above the highest one.</summary>
        LevelAboveHighest,

        /// <summary>The class was deleted.</summary>
        NoClass,
    }

    /// <summary>The selection is answered.</summary>
    /// <param name="fault">What is wrong with the saved character.</param>
    /// <param name="isExtendedClient">If set to <c>true</c>, it's the current desktop or web client.</param>
    [Test]
    public async Task SelectionIsAnsweredAsync([Values] Fault fault, [Values] bool isExtendedClient)
    {
        var version = new ClientVersion(isExtendedClient ? (byte)106 : (byte)6, 3, ClientLanguage.English);
        var (player, output, connection) = await MapDiscriminatorRemoteViewTests.CreatePlayerInSelectionAsync(version, character => Break(character, fault)).ConfigureAwait(false);
        var action = new SelectCharacterAction();
        Exception? error = null;
        try
        {
            await action.SelectCharacterAsync(player, player.Account!.Characters.First().Name).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The connection only logs it.
            error = ex;
        }

        var hasEntered = MapDiscriminatorRemoteViewTests.ReadPackets(output).Any(p => p.Length > 3 && p[2] == 0xF3 && p[3] == 0x03);
        var isEnded = connection.Invocations.Any(i => i.Method.Name == "DisconnectAsync");
        TestContext.Out.WriteLine($"{fault}: entered {hasEntered}, ended {isEnded}, state {player.PlayerState.CurrentState}, {error?.GetType().Name} {error?.Message}");
        Assert.That(hasEntered || isEnded, Is.True, $"No answer. {error}");
        Assert.That(hasEntered, Is.EqualTo(fault is not (Fault.NoClass or Fault.NoMap)), "Whatever can be repaired doesn't keep the character out.");
    }

    private static void Break(Character character, Fault fault)
    {
        void Set(AttributeDefinition stat, float value)
        {
            character.Attributes.Where(a => a.Definition == stat).ToList().ForEach(a => character.Attributes.Remove(a));
            character.Attributes.Add(new StatAttribute(stat, value));
        }

        void AddItem(ItemDefinition? definition, byte slot) => character.Inventory!.Items.Add(new BasicModel.Item { Definition = definition, ItemSlot = slot, Durability = 1 });

        var something = new BasicModel.ItemDefinition { Name = "Something", Width = 1, Height = 1 };
        switch (fault)
        {
            case Fault.NoHealth: Set(Stats.CurrentHealth, -500); break;
            case Fault.HealthIsNoNumber: Set(Stats.CurrentHealth, float.NaN); break;
            case Fault.NoMap: character.CurrentMap = null; break;
            case Fault.WrongPlace: (character.PositionX, character.PositionY) = (255, 255); break;
            case Fault.DeletedSkill: character.LearnedSkills.Add(new BasicModel.SkillEntry { Level = 1 }); break;
            case Fault.SkillTwice:
                var skill = new BasicModel.Skill { Number = 9, Name = "Evil Spirit" };
                character.LearnedSkills.Add(new BasicModel.SkillEntry { Skill = skill });
                character.LearnedSkills.Add(new BasicModel.SkillEntry { Skill = skill });
                break;
            case Fault.DeletedItemWorn: AddItem(null, 0); break;
            case Fault.DeletedItemInBag: AddItem(null, 20); break;
            case Fault.TwoItemsAtOnePlace: AddItem(something, 20); AddItem(something, 20); break;
            case Fault.ItemAtWrongPlace: AddItem(something, 254); break;
            case Fault.NoBag: character.Inventory = null; break;
            case Fault.UnknownKillerState: character.State = (HeroState)77; break;
            case Fault.LevelBelowFirst: Set(Stats.Level, -3); break;
            case Fault.LevelAboveHighest: Set(Stats.Level, 5000); break;
            case Fault.NoClass: character.CharacterClass = null; break;
        }
    }
}
