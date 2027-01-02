// <copyright file="IndirectItemsHaveAUseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization;
using HNMO.PlugIns;

/// <summary>
/// Verifies that every obtainable item which answers "This item can't be used directly"
/// has at least one indirect use (mix, quest, event entry, NPC, or drop-to-open),
/// or is on an explicit reviewed exceptions list.
/// </summary>
[TestFixture]
public class IndirectItemsHaveAUseTests
{
    /// <summary>
    /// Reviewed exceptions: obtainable items that answer "can't be used directly" and have no
    /// indirect consumer yet, kept explicitly with a reason.
    /// </summary>
    private static readonly Dictionary<(byte Group, short Number), string> ReviewedExceptions = new()
    {
        [(13, 71)] = "Moss The Merchant gamble box (Sword/Mace/Spear): BuyNpcItemAction rolls replacement item on purchase; not held in bag.",
        [(13, 72)] = "Moss The Merchant gamble box (Staff): BuyNpcItemAction rolls replacement item on purchase; not held in bag.",
        [(13, 73)] = "Moss The Merchant gamble box (Bow/Crossbow): BuyNpcItemAction rolls replacement item on purchase; not held in bag.",
        [(13, 74)] = "Moss The Merchant gamble box (Scepter): BuyNpcItemAction rolls replacement item on purchase; not held in bag.",
        [(13, 75)] = "Moss The Merchant gamble box (Stick): BuyNpcItemAction rolls replacement item on purchase; not held in bag.",
    };

    /// <summary>
    /// Checks indirect items for the current <c>HNMO_SEASON</c> edition (default <c>s6</c>).
    /// </summary>
    [Test]
    public async Task ObtainableIndirectItemsHaveAUseCurrentSeasonAsync()
    {
        var season = Environment.GetEnvironmentVariable("HNMO_SEASON") ?? "s6";
        await this.VerifyEditionAsync(season, isClassic: false).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks indirect items for Classic (0.97d).
    /// </summary>
    [Test]
    public async Task ObtainableIndirectItemsHaveAUseClassicAsync()
    {
        await this.VerifyEditionAsync("classic", isClassic: true).ConfigureAwait(false);
    }

    private async Task VerifyEditionAsync(string edition, bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase data = isClassic
            ? new Persistence.Initialization.Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await data.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        await using var context = new GameContext(
            configuration,
            provider,
            maps,
            NullLoggerFactory.Instance,
            new PlugInManager([.. configuration.PlugInConfigurations], NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        maps.PlugInManager = context.PlugInManager;
        maps.PathFinderPool = context.PathFinderPool;

        var obtainable = CollectObtainableItems(configuration);

        // Diagnostic for Master Seal of Ascension II (13, 181) in s9:
        var masterSeal2Obtainable = obtainable.TryGetValue((13, 181), out var ms2Sources)
            ? string.Join(", ", ms2Sources)
            : "NOT obtainable";
        TestContext.Out.WriteLine($"[{edition}] Master Seal of Ascension II (13, 181): {masterSeal2Obtainable}");

        var indirectConsumers = CollectIndirectConsumers(context, configuration);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        var consumeAction = new ItemConsumeAction();
        var showMessageMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);

        var unconsumed = new List<string>();
        foreach (var kvp in obtainable.OrderBy(k => k.Key.Group).ThenBy(k => k.Key.Number))
        {
            var (group, number) = kvp.Key;
            var def = configuration.Items.FirstOrDefault(i => i.Group == group && i.Number == number);
            if (def is null)
            {
                continue;
            }

            // Skip wearable items (they are equipped, not consumed directly).
            if (def.ItemSlot is not null)
            {
                continue;
            }

            // Test direct use via ItemConsumeAction.
            showMessageMock.Invocations.Clear();
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = def;
            item.Durability = Math.Max((byte)1, def.Durability);
            item.Level = 0;

            await player.Inventory!.AddItemAsync(0, item).ConfigureAwait(false);
            try
            {
                await consumeAction.HandleConsumeRequestAsync(player, 0, 0xFF, FruitUsage.Undefined).ConfigureAwait(false);
            }
            finally
            {
                if (player.Inventory.GetItem(0) is { } leftover)
                {
                    await player.Inventory.RemoveItemAsync(leftover).ConfigureAwait(false);
                }
            }

            var saidCannotUseDirectly = showMessageMock.Invocations.Any(inv =>
                inv.Method.Name == nameof(IShowMessagePlugIn.ShowMessageAsync)
                && inv.Arguments.Count > 0
                && inv.Arguments[0] is string msg
                && msg.Contains("can't be used directly", StringComparison.Ordinal));

            if (!saidCannotUseDirectly)
            {
                continue;
            }

            if (indirectConsumers.ContainsKey((group, number)))
            {
                continue;
            }

            if (ReviewedExceptions.ContainsKey((group, number)))
            {
                continue;
            }

            var name = def.Name.ValueInNeutralLanguage;
            var sources = string.Join("; ", kvp.Value.Distinct().Take(5));
            unconsumed.Add($"({group}, {number}) {name} [sources: {sources}]");
        }

        if (unconsumed.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[{edition}] Found {unconsumed.Count} obtainable indirect item(s) with no known use:");
            foreach (var line in unconsumed)
            {
                sb.AppendLine("  - " + line);
            }

            Assert.Fail(sb.ToString());
        }
    }

    private static Dictionary<(byte Group, short Number), List<string>> CollectObtainableItems(GameConfiguration config)
    {
        var result = new Dictionary<(byte Group, short Number), List<string>>();

        void Add(ItemDefinition? def, string source)
        {
            if (def is null || !def.IsActive || def.Number < 0)
            {
                return;
            }

            var key = (def.Group, def.Number);
            if (!result.TryGetValue(key, out var list))
            {
                list = [];
                result[key] = list;
            }

            list.Add(source);
        }

        // 1. Cash shop
        if (config.CashShopConfiguration is { } cashShop)
        {
            foreach (var pkg in cashShop.Packages)
            {
                foreach (var product in pkg.Products)
                {
                    Add(product.ItemDefinition, $"CashShop:{pkg.Name.ValueInNeutralLanguage}");
                }
            }
        }

        // 2. NPC shops (spawned NPCs)
        var activeMonsters = config.Maps
            .Where(m => m.IsActive)
            .SelectMany(m => m.MonsterSpawns)
            .Where(s => s.Quantity > 0 && s.MonsterDefinition is { IsActive: true })
            .Select(s => s.MonsterDefinition!)
            .Distinct()
            .ToList();

        foreach (var npc in activeMonsters)
        {
            if (npc.MerchantStore is { } store)
            {
                foreach (var item in store.Items)
                {
                    Add(item.Definition, $"NpcShop:{npc.Designation.ValueInNeutralLanguage}");
                }
            }
        }

        // 3. Drop groups (global, active maps, spawned monsters)
        foreach (var dg in config.DropItemGroups.Where(d => d.Chance > 0))
        {
            foreach (var item in dg.PossibleItems)
            {
                Add(item, $"GlobalDrop:{dg.Description.ValueInNeutralLanguage}");
            }
        }

        foreach (var map in config.Maps.Where(m => m.IsActive))
        {
            foreach (var dg in map.DropItemGroups.Where(d => d.Chance > 0))
            {
                foreach (var item in dg.PossibleItems)
                {
                    Add(item, $"MapDrop:{map.Name.ValueInNeutralLanguage}");
                }
            }
        }

        foreach (var monster in activeMonsters)
        {
            foreach (var dg in monster.DropItemGroups.Where(d => d.Chance > 0))
            {
                foreach (var item in dg.PossibleItems)
                {
                    Add(item, $"MonsterDrop:{monster.Designation.ValueInNeutralLanguage}");
                }
            }
        }

        // 4. Boxes (DropItems on active items; also iterate transitively if a box drops a box)
        bool addedFromBox;
        do
        {
            addedFromBox = false;
            foreach (var (group, number) in result.Keys.ToList())
            {
                var def = config.Items.FirstOrDefault(i => i.Group == group && i.Number == number);
                if (def is null)
                {
                    continue;
                }

                foreach (var dg in def.DropItems.Where(d => d.Chance > 0))
                {
                    foreach (var item in dg.PossibleItems)
                    {
                        var had = result.ContainsKey((item.Group, item.Number));
                        Add(item, $"Box:{def.Name.ValueInNeutralLanguage}");
                        if (!had && result.ContainsKey((item.Group, item.Number)))
                        {
                            addedFromBox = true;
                        }
                    }
                }
            }
        }
        while (addedFromBox);

        // 5. Event prizes (MiniGameDefinitions)
        foreach (var mg in config.MiniGameDefinitions)
        {
            foreach (var reward in mg.Rewards)
            {
                if (reward.ItemReward is { } dg)
                {
                    foreach (var item in dg.PossibleItems)
                    {
                        Add(item, $"MiniGameReward:{mg.Name.ValueInNeutralLanguage}");
                    }
                }
            }
        }

        // 6. Mix results (ItemCraftings on spawned NPCs)
        foreach (var npc in activeMonsters)
        {
            foreach (var crafting in npc.ItemCraftings)
            {
                if (crafting.SimpleCraftingSettings is { } settings)
                {
                    foreach (var res in settings.ResultItems)
                    {
                        Add(res.ItemDefinition, $"MixResult:{crafting.Name.ValueInNeutralLanguage}");
                    }
                }
            }
        }

        // 7. Quest prizes
        foreach (var npc in activeMonsters)
        {
            foreach (var quest in npc.Quests)
            {
                foreach (var reward in quest.Rewards)
                {
                    if (reward.ItemReward?.Definition is { } def)
                    {
                        Add(def, $"QuestReward:{quest.Name.ValueInNeutralLanguage}");
                    }
                }
            }
        }

        return result;
    }

    private static Dictionary<(byte Group, short Number), List<string>> CollectIndirectConsumers(GameContext context, GameConfiguration config)
    {
        var result = new Dictionary<(byte Group, short Number), List<string>>();

        void Add(byte group, short number, string consumer)
        {
            var key = (group, number);
            if (!result.TryGetValue(key, out var list))
            {
                list = [];
                result[key] = list;
            }

            list.Add(consumer);
        }

        void AddDef(ItemDefinition? def, string consumer)
        {
            if (def is not null)
            {
                Add(def.Group, def.Number, consumer);
            }
        }

        // 1. Mixes (RequiredItems)
        foreach (var crafting in config.Monsters.SelectMany(m => m.ItemCraftings))
        {
            if (crafting.SimpleCraftingSettings is { } settings)
            {
                foreach (var req in settings.RequiredItems)
                {
                    foreach (var reqItem in req.PossibleItems)
                    {
                        AddDef(reqItem, $"Mix:{crafting.Name.ValueInNeutralLanguage}");
                    }
                }
            }
        }

        // BaseEventTicketCrafting subclasses (BloodCastleTicketCrafting, DevilSquareTicketCrafting, IllusionTempleTicketCrafting)
        Add(13, 16, "BloodCastleTicketCrafting (Scroll of Archangel)");
        Add(13, 17, "BloodCastleTicketCrafting (Blood Bone)");
        Add(14, 17, "DevilSquareTicketCrafting (Devil's Eye)");
        Add(14, 18, "DevilSquareTicketCrafting (Devil's Key)");
        Add(13, 49, "IllusionTempleTicketCrafting (Old Scroll)");
        Add(13, 50, "IllusionTempleTicketCrafting (Illusion Sorcerer Covenant)");

        // Blood Castle quest turn-in (BloodCastleContext.TalkToNpcArchangelAsync / BloodCastleItemExtensions)
        Add(13, 19, "BloodCastleContext.TalkToNpcArchangelAsync (Weapon of Archangel)");

        // JewelMixes (ItemStackAction / Lahap)
        foreach (var jewelMix in config.JewelMixes)
        {
            AddDef(jewelMix.SingleJewel, "ItemStackAction (Lahap mix)");
            AddDef(jewelMix.MixedJewel, "ItemStackAction (Lahap unmix)");
        }

        // 2. Quests (RequiredItems)
        foreach (var quest in config.Monsters.SelectMany(m => m.Quests))
        {
            foreach (var req in quest.RequiredItems)
            {
                AddDef(req.Item, $"Quest:{quest.Name.ValueInNeutralLanguage}");
            }
        }

        // 3. Event entry
        foreach (var mg in config.MiniGameDefinitions)
        {
            AddDef(mg.TicketItem, $"MiniGame:{mg.Name.ValueInNeutralLanguage}");
            AddDef(mg.FreeTicketItem, $"MiniGame:{mg.Name.ValueInNeutralLanguage}");
        }

        // EnterDoppelgangerAction
        Add(14, 111, "EnterDoppelgangerAction");
        Add(13, 125, "EnterDoppelgangerAction");

        // EnterImperialGuardianAction
        Add(14, 102, "EnterImperialGuardianAction");
        Add(14, 109, "EnterImperialGuardianAction");
        Add(13, 127, "EnterImperialGuardianAction");

        // 4. NPCs (ItemRegistrationConfiguration, CastleSiege Sign of Lord)
        var regPlugIn = context.Configuration.PlugInConfigurations
            .Select(c => c.GetConfiguration<ItemRegistrationConfiguration>(null))
            .FirstOrDefault(c => c is not null)
            ?? new ItemRegistrationConfiguration();
        foreach (var rule in regPlugIn.Rules)
        {
            Add(rule.AcceptedItemGroup, rule.AcceptedItemNumber, $"NpcRegistration:{rule.NpcNumber}");
        }

        // 5. Dropping on ground (ItemBoxDroppedPlugIn, LostMapDroppedPlugIn, SymbolOfKundunStackedPlugIn)
        foreach (var def in config.Items.Where(i => i.DropItems.Count > 0))
        {
            AddDef(def, "ItemBoxDroppedPlugIn");
        }

        Add(14, 28, "LostMapDroppedPlugIn");
        Add(14, 29, "SymbolOfKundunStackedPlugIn");
        Add(14, 101, "SuspiciousScrapOfPaperStackedPlugIn");
        Add(14, 110, "SignOfDimensionsStackedPlugIn");

        return result;
    }
}
