// <copyright file="OnboardingPlugInLoginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns.Onboarding;

/// <summary>
/// The starter kit through the plug-in's login path (<see cref="OnboardingPlugIn.PlayerStateChangedAsync"/>), not only
/// through the engine: a new character which enters the world gets the kit, once, also when it enters again.
/// </summary>
[TestFixture]
public class OnboardingPlugInLoginTests
{
    /// <summary>
    /// A new character which enters the world from the character selection gets the kit's zen; a second login gives no
    /// second kit. The negative control: a character which isn't new gets nothing.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ANewCharacterGetsTheKitOnceAtItsLoginAsync()
    {
        var plugIn = new OnboardingPlugIn { Configuration = ZenOnlyKit() };
        var player = await CreatePlayerAsync("kit" + Guid.NewGuid().ToString("N")[..8], createdUtc: DateTime.UtcNow, level: 1).ConfigureAwait(false);
        var before = player.Money;

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await WaitForAsync(() => player.Money == before + 1234).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(before + 1234), "the kit's zen arrived");
        var characterId = player.SelectedCharacter!.Id.ToString();
        Assert.That(plugIn.GetEngine().Owed(characterId), Is.Empty, "and nothing waits");

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(before + 1234), "no second kit at the next login");

        var old = await CreatePlayerAsync("old" + Guid.NewGuid().ToString("N")[..8], createdUtc: DateTime.UtcNow.AddYears(-1), level: 200).ConfigureAwait(false);
        var oldMoney = old.Money;
        await plugIn.PlayerStateChangedAsync(old, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(old.Money, Is.EqualTo(oldMoney), "a character which isn't new gets nothing");
    }

    /// <summary>The plug-in takes the shop step out where the cash shop is off, and has it where the shop is on.</summary>
    /// <param name="isOpen">Whether the cash shop is on.</param>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheShopStepFollowsTheCashShopOfTheRealmAsync([Values] bool isOpen)
    {
        var configuration = ZenOnlyKit();
        configuration.Steps = [new OnboardingStep { Id = "shop", Kind = OnboardingStepKind.OpenCashShop, Target = 1 }];
        var plugIn = new OnboardingPlugIn { Configuration = configuration };
        var player = await CreatePlayerAsync("shop" + Guid.NewGuid().ToString("N")[..6], createdUtc: DateTime.UtcNow, level: 1).ConfigureAwait(false);
        player.GameContext.Configuration.CashShopConfiguration = new HNMO.Persistence.BasicModel.CashShopConfiguration();
        if (isOpen)
        {
            player.GameContext.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn(), true);
        }

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(plugIn.GetEngine().CurrentStep(player.SelectedCharacter!.Id.ToString())?.Id, Is.EqualTo(isOpen ? "shop" : null));
    }

    /// <summary>
    /// Starter-kit delivery completes before <see cref="OnboardingPlugIn.PlayerStateChangedAsync"/> returns, so an
    /// immediate consume after world entry never collides with starter potions on the same inventory slot.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task StarterKitDeliveryFinishesBeforeEnterWorldReturnsSoImmediateConsumeNeverCollidesAsync()
    {
        var plugIn = new OnboardingPlugIn { Configuration = DefaultItemsAndBuffKit() };
        for (var i = 0; i < 40; i++)
        {
            var login = $"sk{i:D2}" + Guid.NewGuid().ToString("N")[..4];
            var player = await CreatePlayerAsync(login, createdUtc: DateTime.UtcNow, level: 1).ConfigureAwait(false);
            ConfigureStarterAndConsumableItems(player.GameContext.Configuration);

            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

            // Immediately verify delivery without polling and immediately consume from the next free slot.
            Assert.That(
                player.Inventory!.Items.Count(it => it.Definition is { Group: 14, Number: 1 }),
                Is.EqualTo(3),
                $"starter healing potions should arrive before PlayerStateChangedAsync returns (iteration {i})");
            Assert.That(player.MagicEffectList.ContainsEffect(43), Is.True, "starter seal should already be active");

            var wine = player.PersistenceContext.CreateNew<Item>();
            wine.Definition = player.GameContext.Configuration.Items.Single(d => d.Group == 14 && d.Number == 85);
            wine.Durability = 1;
            var slot = player.Inventory.CheckInvSpace(wine) ?? throw new InvalidOperationException("no free slot");
            Assert.That(await player.Inventory.AddItemAsync(slot, wine).ConfigureAwait(false), Is.True);
            await new ItemConsumeAction().HandleConsumeRequestAsync(player, slot, slot, FruitUsage.Undefined).ConfigureAwait(false);
            Assert.That(player.Inventory.GetItem(slot), Is.Null, $"consumed slot must remain free on iteration {i}");
        }
    }

    /// <summary>
    /// <see cref="OnboardingPlugIn.ClaimAsync"/> acquires <see cref="Player.RunPersistenceExclusiveAsync(Func{ValueTask}, CancellationToken)"/>
    /// so reward item placement waits until an active caller releases the player's inventory and persistence lock.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ClaimAsyncWaitsForPlayerPersistenceLockBeforeMutatingInventoryAsync()
    {
        var plugIn = new OnboardingPlugIn { Configuration = DefaultItemsAndBuffKit() };
        var login = "lk" + Guid.NewGuid().ToString("N")[..6];
        var player = await CreatePlayerAsync(login, createdUtc: DateTime.UtcNow, level: 1).ConfigureAwait(false);
        ConfigureStarterAndConsumableItems(player.GameContext.Configuration);

        // Fill every bag slot so the starter kit stays waiting in Owed when entering the world.
        var potionDef = player.GameContext.Configuration.Items.Single(d => d.Group == 14 && d.Number == 1);
        var fillers = new List<Item>();
        while (player.Inventory!.CheckInvSpace(new HNMO.Persistence.BasicModel.Item { Definition = potionDef }) is { } fillSlot)
        {
            var filler = player.PersistenceContext.CreateNew<Item>();
            filler.Definition = potionDef;
            filler.Durability = 1;
            Assert.That(await player.Inventory.AddItemAsync(fillSlot, filler).ConfigureAwait(false), Is.True);
            fillers.Add(filler);
        }

        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        var characterId = player.SelectedCharacter!.Id.ToString();
        Assert.That(plugIn.GetEngine().Owed(characterId), Has.Count.EqualTo(1), "kit waits while bag is full");

        // Free bag space while holding the persistence lock, start ClaimAsync concurrently, and assert it blocks
        // until the lock holder releases.
        var enteredLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task claimTask = Task.CompletedTask;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            foreach (var filler in fillers)
            {
                await player.Inventory.RemoveItemAsync(filler).ConfigureAwait(false);
            }

            Assert.That(player.Inventory.Items, Is.Empty);
            using (ExecutionContext.SuppressFlow())
            {
                claimTask = Task.Run(() => plugIn.ClaimAsync(player).AsTask());
            }

            enteredLock.TrySetResult();
            await Task.Delay(150).ConfigureAwait(false);
            Assert.That(claimTask.IsCompleted, Is.False, "ClaimAsync must wait for the player's persistence lock");
            Assert.That(player.Inventory.Items, Is.Empty, "inventory must not be modified while lock is held");
            releaseLock.TrySetResult();
        }).ConfigureAwait(false);

        await enteredLock.Task.ConfigureAwait(false);
        await releaseLock.Task.ConfigureAwait(false);
        await claimTask.ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Count(it => it.Definition is { Group: 14, Number: 1 }), Is.EqualTo(3));
        Assert.That(plugIn.GetEngine().Owed(characterId), Is.Empty);
    }

    private static OnboardingConfiguration DefaultItemsAndBuffKit()
    {
        var configuration = new OnboardingConfiguration { FileName = string.Empty };
        var kit = configuration.StarterKit;
        kit.Enabled = true;
        kit.ItemsEnabled = true;
        kit.Items = [new StarterKitItem { Group = 14, Number = 1, Count = 3, Durability = 3 }];
        kit.ZenEnabled = true;
        kit.Zen = 1234;
        kit.CoinsEnabled = false;
        kit.PointsEnabled = false;
        kit.ExperienceBuff = new StarterKitBuffConfiguration { Enabled = true, ItemGroup = 13, ItemNumber = 43, Minutes = 60 };
        return configuration;
    }

    private static void ConfigureStarterAndConsumableItems(GameConfiguration gameConfiguration)
    {
        static ItemDefinition MakeConsumable(byte group, short number, string name, short effectNumber, byte subType)
        {
            var effect = new HNMO.Persistence.BasicModel.MagicEffectDefinition
            {
                Number = effectNumber,
                SubType = subType,
                Name = name,
                Duration = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue { ConstantValue = { Value = 1800 } },
                PowerUpDefinitions =
                {
                    new HNMO.Persistence.BasicModel.PowerUpDefinition
                    {
                        TargetAttribute = Stats.TotalStrength,
                        Boost = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue { ConstantValue = { Value = 20 } },
                    },
                },
            };
            return new HNMO.Persistence.BasicModel.ItemDefinition
            {
                Group = group,
                Number = number,
                Name = name,
                Width = 1,
                Height = 1,
                Durability = 3,
                ConsumeEffect = effect,
            };
        }

        gameConfiguration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 1,
            Name = "Small Healing Potion",
            Width = 1,
            Height = 1,
            Durability = 3,
        });
        gameConfiguration.Items.Add(MakeConsumable(13, 43, "Seal of Ascension", 43, 40));
        gameConfiguration.Items.Add(MakeConsumable(14, 85, "Cherry Blossom Wine", 85, 85));
    }

    private static OnboardingConfiguration ZenOnlyKit()
    {
        var configuration = new OnboardingConfiguration { FileName = string.Empty };
        var kit = configuration.StarterKit;
        kit.Enabled = true;
        kit.ItemsEnabled = false;
        kit.ZenEnabled = true;
        kit.Zen = 1234;
        kit.CoinsEnabled = false;
        kit.PointsEnabled = false;
        kit.ExperienceBuff.Enabled = false;
        return configuration;
    }

    private static async Task<Player> CreatePlayerAsync(string login, DateTime createdUtc, int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.Account!.LoginName = login;
        var character = player.SelectedCharacter!;
        character.Id = Guid.NewGuid();
        character.Name = login;
        character.CreateDate = createdUtc;
        player.Attributes![HNMO.GameLogic.Attributes.Stats.Level] = level;
        return player;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }
    }
}
