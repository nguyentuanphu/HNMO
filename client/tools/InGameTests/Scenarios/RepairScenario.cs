using System.Text.Json;
using MuMain.Tools.InGameTests.Clients;

namespace MuMain.Tools.InGameTests.Scenarios;

/// <summary>
/// Repairing worn items across inventory self-repair and blacksmith repairs: checks the
/// level-50 gate, repair-mode toggles and closing reset, unrepairable items, trade
/// refusal, bag-item exclusion from "Repair all", the 2.5x self-repair surcharge, and
/// exact zen charges. Applies across Season 6.3, Season 9, and Classic 0.97d; Arena
/// starts with template equipment, zero zen, and no blacksmith access, so it is N/A there.
/// </summary>
internal sealed class RepairScenario : Scenario
{
    private const string Player = "player";
    private const string Partner = "partner";
    private const int GlovesSlot = 5;
    private const int BootsSlot = 6;
    // Excellent Leather Boots (DropLevel 5, base Str req 80, +25 excl bonus): 20 + 80 * (5 + 25) * 3 / 100 = 92.
    private const int BootsStrengthRequirement = 92;

    private const string LorenciaGate = "Lorencia";
    private const int LorenciaMap = 0;
    private const int MeetingX = 135;
    private const int MeetingY = 128;

    private const string JewelName = "Jewel of Bless";

    private static readonly TimeSpan ServerAnswer = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RefusalWait = TimeSpan.FromSeconds(2);

    public override string Name => "repair";

    public override string Description => "worn items are repaired with the inventory's repair mode and at a blacksmith, checking prices, toggles, gates and exclusions";

    public override ScenarioCategory Category => ScenarioCategory.NpcInteractions;

    public override IReadOnlyList<string> Roles => [Player, Partner];

    public override int StepCount => 15;

    public override async Task RunAsync(ScenarioContext context)
    {
        var player = context.Client(Player);
        var partner = context.Client(Partner);
        var character = TestAccounts.Repairer;
        var partnerCharacter = TestAccounts.RepairPartner;
        var blacksmith = Npcs.Hanzo;

        var (gloves, boots) = await context.StepAsync(
            $"Log in as {character.Name}",
            $"{character.Name} enters the world in Lorencia wearing worn gloves and boots.",
            async () =>
            {
                await player.EnterWorldAsync(character.Account, character.Password, character.Name);
                var initialGloves = await DamagedItemAtAsync(player, "equipment", GlovesSlot);
                var initialBoots = await DamagedItemAtAsync(player, "equipment", BootsSlot);
                return (initialGloves, initialBoots);
            },
            [Player]);

        await context.StepAsync(
            $"Log in as {partnerCharacter.Name}",
            $"{partnerCharacter.Name} (level 41) enters the world in Lorencia.",
            () => partner.EnterWorldAsync(partnerCharacter.Account, partnerCharacter.Password, partnerCharacter.Name),
            [Partner]);

        await context.StepAsync(
            $"Check the level-50 repair gate on {partnerCharacter.Name}",
            $"{partnerCharacter.Name} opens the inventory: the repair button is hidden and L does not turn repair mode on.",
            async () =>
            {
                await OpenInventoryAndWaitAsync(context, partner);
                await Expect.StillAfterAsync(
                    async () => !await partner.HasElementAsync("inventory.repair"),
                    RefusalWait,
                    $"{partnerCharacter.Name} is below level 50, yet inventory.repair is shown");
                await partner.SendAsync("hotkey", new { key = "l" });
                await Expect.StillAfterAsync(
                    async () => !(await partner.StateAsync()).GetProperty("repair_mode").GetBoolean(),
                    RefusalWait,
                    $"{partnerCharacter.Name} is below level 50, yet L turned repair mode on");
                await CloseInventoryAndWaitAsync(context, partner);
            },
            [Partner]);

        await context.StepAsync(
            $"Talk to {blacksmith.Name} as {partnerCharacter.Name}",
            $"Below level 50, {blacksmith.Name}'s shop still offers repair buttons.",
            async () =>
            {
                await partner.WarpAsync(LorenciaGate, LorenciaMap);
                await Npcs.WalkUpToAsync(partner, blacksmith);
                await OpenRepairShopAsync(partner, blacksmith);
                await CloseWindowWithEscapeAsync(context, partner, "npc_shop");
            },
            [Partner]);

        var (selfGlovesPrice, selfBootsPrice) = await context.StepAsync(
            "Open the inventory, read self-repair prices, and test an unrepairable jewel",
            "The inventory repair button turns repair mode on, reports self-repair prices for damaged equipment, and ignores clicks on unrepairable bag items.",
            async () =>
            {
                await OpenInventoryAndWaitAsync(context, player);
                await Expect.EventuallyAsync(
                    () => player.HasElementAsync("inventory.repair"),
                    ServerAnswer,
                    "inventory.repair is not shown for level 91");
                Expect.That(!(await player.StateAsync()).GetProperty("repair_mode").GetBoolean(), "repair mode started on before toggling");

                await player.ClickElementAsync("inventory.repair");
                await ExpectRepairModeAsync(player, true, "inventory.repair did not turn repair mode on");

                var glovesRepairPrice = (await DamagedItemAtAsync(player, "equipment", GlovesSlot)).RepairPrice
                    ?? throw new ScenarioFailedException($"'{gloves.Name}' showed no self-repair price");
                var bootsRepairPrice = (await DamagedItemAtAsync(player, "equipment", BootsSlot)).RepairPrice
                    ?? throw new ScenarioFailedException($"'{boots.Name}' showed no self-repair price");
                Expect.That(glovesRepairPrice > 0 && bootsRepairPrice > 0, "self-repair prices must be positive");

                var unrepairable = await FindBagItemByNameAsync(player, JewelName);
                Expect.That(unrepairable.RepairPrice is null, $"'{unrepairable.Name}' should not show a repair price");
                var zenBefore = await player.ZenAsync();
                await player.ClickSlotAsync("inventory", unrepairable.Slot);
                await Expect.StillAfterAsync(
                    async () =>
                    {
                        var now = await ItemAtAsync(player, "inventory", unrepairable.Slot);
                        var state = await player.StateAsync();
                        return now is not null
                               && now.Durability == unrepairable.Durability
                               && state.GetProperty("zen").GetInt64() == zenBefore
                               && state.GetProperty("repair_mode").GetBoolean();
                    },
                    RefusalWait,
                    $"clicking unrepairable '{unrepairable.Name}' changed durability, zen, or repair mode");

                return (glovesRepairPrice, bootsRepairPrice);
            },
            [Player]);

        await context.StepAsync(
            "Toggle the inventory repair button off and verify closing resets repair mode",
            "Clicking inventory.repair turns repair mode off; turning it back on and closing the inventory with I resets repair mode to false.",
            async () =>
            {
                await player.ClickElementAsync("inventory.repair");
                await ExpectRepairModeAsync(player, false, "inventory.repair did not turn repair mode off");

                await player.ClickElementAsync("inventory.repair");
                await ExpectRepairModeAsync(player, true, "inventory.repair did not turn repair mode back on");

                await CloseInventoryAndWaitAsync(context, player);
                await ExpectRepairModeAsync(player, false, "closing the inventory did not reset repair mode");
            },
            [Player]);

        await context.StepAsync(
            $"Walk {character.Name} to the meeting spot in Lorencia",
            $"{character.Name} stands at ({MeetingX},{MeetingY}) for a trade.",
            async () =>
            {
                await player.WarpAsync(LorenciaGate, LorenciaMap);
                await Meeting.WalkToAsync(player, MeetingX, MeetingY);
            },
            [Player]);

        await context.StepAsync(
            $"Walk {partnerCharacter.Name} up to {character.Name}",
            $"{partnerCharacter.Name} moves next to {character.Name} so a trade can open.",
            async () =>
            {
                await partner.WarpAsync(LorenciaGate, LorenciaMap);
                await Meeting.WalkUpToAsync(partner, player, partnerCharacter.Name);
            },
            [Partner]);

        await context.StepAsync(
            $"Ask {partnerCharacter.Name} for a trade",
            $"{partnerCharacter.Name} receives the trade confirmation dialog.",
            () => Trading.RequestAsync(player, partner, partnerCharacter.Name),
            [Partner]);

        await context.StepAsync(
            "Accept the trade and verify repairs are blocked while trading",
            $"With the trade open, inventory.repair is hidden and attempting L + click keeps '{gloves.Name}' damaged and zen unchanged.",
            async () =>
            {
                await Trading.AcceptAsync(context, player, partner);
                await Expect.EventuallyAsync(
                    async () =>
                    {
                        var windows = await player.OpenWindowsAsync();
                        return windows.Contains("trade") && windows.Contains("inventory");
                    },
                    ServerAnswer,
                    "trade and inventory did not both open");
                await Expect.EventuallyAsync(
                    async () => !await player.HasElementAsync("inventory.repair"),
                    ServerAnswer,
                    "inventory.repair stayed visible while the trade window is open");

                var zenBefore = await player.ZenAsync();
                await player.SendAsync("hotkey", new { key = "l" });
                await Task.Delay(TimeSpan.FromMilliseconds(250));
                if ((await player.StateAsync()).GetProperty("repair_mode").GetBoolean())
                {
                    await player.ClickSlotAsync("equipment", GlovesSlot);
                }

                await Expect.StillAfterAsync(
                    async () =>
                    {
                        var current = await ItemAtAsync(player, "equipment", GlovesSlot);
                        return current is not null
                               && current.Durability == gloves.Durability
                               && await player.ZenAsync() == zenBefore;
                    },
                    RefusalWait,
                    $"repairing '{gloves.Name}' succeeded while the trade window was open");

                if ((await player.StateAsync()).GetProperty("repair_mode").GetBoolean())
                {
                    await player.SendAsync("hotkey", new { key = "l" });
                }

                await CloseWindowWithEscapeAsync(context, player, "trade");
                await Expect.EventuallyAsync(
                    async () => !(await partner.OpenWindowsAsync()).Contains("trade"),
                    ServerAnswer,
                    $"{partnerCharacter.Name}'s trade window did not close after Escape");
            });

        await context.StepAsync(
            $"Press L and click '{gloves.Name}' to self-repair it",
            $"'{gloves.Name}' reaches {gloves.MaxDurability} durability and zen drops by the exact displayed price ({selfGlovesPrice:N0}).",
            async () =>
            {
                await OpenInventoryAndWaitAsync(context, player);
                await ExpectRepairModeAsync(player, false, "repair mode stayed on after reopening the inventory");
                await Expect.EventuallyAsync(
                    () => player.HasElementAsync("inventory.repair"),
                    ServerAnswer,
                    "inventory.repair did not reappear after closing the trade");
                await Keys.PressUntilAsync(
                    context,
                    player,
                    "l",
                    async () => (await player.StateAsync()).GetProperty("repair_mode").GetBoolean(),
                    "L did not turn repair mode on");

                var zenBefore = await player.ZenAsync();
                await player.ClickSlotAsync("equipment", GlovesSlot);
                await ExpectDurabilityAsync(player, "equipment", GlovesSlot, gloves.MaxDurability);
                await ExpectExactChargeAsync(context, player, zenBefore, selfGlovesPrice, gloves.Name);
            },
            [Player]);

        await context.StepAsync(
            $"Raise strength to {BootsStrengthRequirement} for re-equipping '{boots.Name}'",
            $"{character.Name} spends level-up points on strength in the character window so '{boots.Name}' can be worn again later.",
            () => EnsureStrengthAsync(context, player, BootsStrengthRequirement),
            [Player]);

        var bagSlot = await context.StepAsync(
            $"Move damaged '{boots.Name}' to the bag and walk to {blacksmith.Name}",
            $"Repair mode turns off, '{boots.Name}' moves into a free inventory square while still worn ({boots.Durability}/{boots.MaxDurability}), and {character.Name} reaches {blacksmith.Name}.",
            async () =>
            {
                await OpenInventoryAndWaitAsync(context, player);
                if ((await player.StateAsync()).GetProperty("repair_mode").GetBoolean())
                {
                    await Keys.PressUntilAsync(
                        context,
                        player,
                        "l",
                        async () => !(await player.StateAsync()).GetProperty("repair_mode").GetBoolean(),
                        "L did not turn repair mode off");
                }

                var targetSlot = await MoveBootsToBagAsync(player, boots);
                await CloseInventoryAndWaitAsync(context, player);
                await player.WarpAsync(LorenciaGate, LorenciaMap);
                await Npcs.WalkUpToAsync(player, blacksmith);
                return targetSlot;
            },
            [Player]);

        await context.StepAsync(
            $"Talk to {blacksmith.Name} and verify Repair all excludes bag items",
            $"With '{boots.Name}' in bag slot {bagSlot} and all equipped items full, repair_all_price is 0 and pressing Repair all leaves '{boots.Name}' untouched.",
            async () =>
            {
                await OpenRepairShopAsync(player, blacksmith);
                var repairAllPrice = (await player.StateAsync()).GetProperty("npc_shop").GetProperty("repair_all_price").GetInt64();
                Expect.That(repairAllPrice == 0, $"repair_all_price is {repairAllPrice:N0} instead of 0 when only a bag item is damaged");

                var bagBoots = await DamagedItemAtAsync(player, "inventory", bagSlot);
                Expect.That(bagBoots.RepairPrice is > 0, $"bag '{boots.Name}' did not show an NPC repair price");

                var zenBefore = await player.ZenAsync();
                await player.ClickElementAsync("npc_shop.repair_all");
                await Expect.StillAfterAsync(
                    async () =>
                    {
                        var now = await ItemAtAsync(player, "inventory", bagSlot);
                        return now is not null
                               && now.Durability == boots.Durability
                               && await player.ZenAsync() == zenBefore;
                    },
                    RefusalWait,
                    $"Repair all modified bag '{boots.Name}' or charged zen");
            },
            [Player]);

        await context.StepAsync(
            $"Re-equip '{boots.Name}', verify the 2.5x price, toggle Repair, and press Repair all",
            $"Re-equipped '{boots.Name}' matches the 2.5x self-repair surcharge ({selfBootsPrice:N0} vs NPC), npc_shop.repair toggles repair mode, and Repair all restores {boots.MaxDurability} durability for exact zen.",
            async () =>
            {
                await CloseWindowWithEscapeAsync(context, player, "npc_shop");
                await OpenInventoryAndWaitAsync(context, player);
                await EquipBootsFromBagAsync(player, boots.Name, bagSlot);
                await CloseInventoryAndWaitAsync(context, player);

                await OpenRepairShopAsync(player, blacksmith);
                var npcBootsPrice = (await DamagedItemAtAsync(player, "equipment", BootsSlot)).RepairPrice
                    ?? throw new ScenarioFailedException($"'{boots.Name}' showed no NPC repair price");
                ExpectSelfRepairSurcharge(context, npcBootsPrice, selfBootsPrice, boots.Name);

                var repairAllPrice = (await player.StateAsync()).GetProperty("npc_shop").GetProperty("repair_all_price").GetInt64();
                Expect.That(repairAllPrice == npcBootsPrice, $"repair_all_price ({repairAllPrice:N0}) does not match NPC repair price ({npcBootsPrice:N0})");

                await player.ClickElementAsync("npc_shop.repair");
                await ExpectRepairModeAsync(player, true, "npc_shop.repair did not turn repair mode on");
                await player.ClickElementAsync("npc_shop.repair");
                await ExpectRepairModeAsync(player, false, "npc_shop.repair did not turn repair mode off");

                var zenBefore = await player.ZenAsync();
                await player.ClickElementAsync("npc_shop.repair_all");
                await ExpectDurabilityAsync(player, "equipment", BootsSlot, boots.MaxDurability);
                await ExpectExactChargeAsync(context, player, zenBefore, repairAllPrice, "everything");
            },
            [Player]);
    }

    private sealed record ItemEntry(int Slot, string Name, int Durability, int MaxDurability, int Width, int Height, long? RepairPrice);

    private static async Task OpenInventoryAndWaitAsync(ScenarioContext context, GameClient client)
    {
        if ((await client.OpenWindowsAsync()).Contains("inventory"))
        {
            return;
        }

        await Keys.PressUntilAsync(
            context,
            client,
            "i",
            async () => (await client.OpenWindowsAsync()).Contains("inventory"),
            $"the {client.Role}'s inventory did not open");
    }

    private static async Task CloseInventoryAndWaitAsync(ScenarioContext context, GameClient client)
    {
        if (!(await client.OpenWindowsAsync()).Contains("inventory"))
        {
            return;
        }

        await Keys.PressUntilAsync(
            context,
            client,
            "i",
            async () => !(await client.OpenWindowsAsync()).Contains("inventory"),
            $"the {client.Role}'s inventory did not close");
    }

    private static Task CloseWindowWithEscapeAsync(ScenarioContext context, GameClient client, string window)
        => Keys.PressUntilAsync(
            context,
            client,
            "escape",
            async () => !(await client.OpenWindowsAsync()).Contains(window),
            $"the {client.Role}'s {window} window did not close on Escape");

    private static async Task OpenRepairShopAsync(GameClient client, Npc blacksmith)
    {
        await Npcs.TalkAsync(client, blacksmith, "npc_shop");
        await Expect.EventuallyAsync(
            async () => (await client.StateAsync()).GetProperty("npc_shop") is { ValueKind: JsonValueKind.Object } shop
                        && shop.GetProperty("repair_shop").GetBoolean(),
            ServerAnswer,
            $"{blacksmith.Name}'s shop has no repair buttons");
    }

    private static Task ExpectRepairModeAsync(GameClient client, bool expected, string failure)
        => Expect.EventuallyAsync(
            async () => (await client.StateAsync()).GetProperty("repair_mode").GetBoolean() == expected,
            ServerAnswer,
            failure);

    private static async Task<ItemEntry?> ItemAtAsync(GameClient client, string list, int slot)
    {
        var state = await client.StateAsync();
        foreach (var item in state.GetProperty(list).EnumerateArray())
        {
            if (item.GetProperty("slot").GetInt32() == slot)
            {
                return ReadItem(item);
            }
        }

        return null;
    }

    private static async Task<ItemEntry> DamagedItemAtAsync(GameClient client, string list, int slot)
    {
        ItemEntry? found = null;
        await Expect.EventuallyAsync(
            async () => (found = await ItemAtAsync(client, list, slot)) is not null,
            ServerAnswer,
            $"no item found in {list} slot {slot}; HNMO test data expects {client.Role} to hold one there");
        Expect.That(
            found!.Durability < found.MaxDurability,
            $"'{found.Name}' in {list} slot {slot} is not worn ({found.Durability} of {found.MaxDurability}); nothing to repair");
        return found;
    }

    private static async Task<ItemEntry> FindBagItemByNameAsync(GameClient client, string name)
    {
        var state = await client.StateAsync();
        foreach (var item in state.GetProperty("inventory").EnumerateArray())
        {
            var entry = ReadItem(item);
            if (string.Equals(entry.Name, name, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        throw new ScenarioFailedException($"'{name}' is not in {client.Role}'s inventory");
    }

    private static ItemEntry ReadItem(JsonElement item)
        => new(
            item.GetProperty("slot").GetInt32(),
            item.GetProperty("name").GetString() ?? string.Empty,
            item.GetProperty("durability").GetInt32(),
            item.GetProperty("max_durability").GetInt32(),
            item.TryGetProperty("width", out var width) ? width.GetInt32() : 1,
            item.TryGetProperty("height", out var height) ? height.GetInt32() : 1,
            item.TryGetProperty("repair_price", out var price) ? price.GetInt64() : null);

    private static async Task EnsureStrengthAsync(ScenarioContext context, GameClient client, int requiredStrength)
    {
        var (strength, points) = await StatStateAsync(client);
        if (strength >= requiredStrength)
        {
            return;
        }

        Expect.That(
            strength + points >= requiredStrength,
            $"{client.Role} needs {requiredStrength} strength to re-equip boots, but only has {strength} plus {points} points");

        if (!(await client.OpenWindowsAsync()).Contains("character"))
        {
            await Keys.PressUntilAsync(
                context,
                client,
                "c",
                () => client.HasElementAsync("character.stat.strength"),
                $"the {client.Role}'s character window shows no '+' button for strength");
        }
        else
        {
            await Expect.EventuallyAsync(
                () => client.HasElementAsync("character.stat.strength"),
                ServerAnswer,
                $"the {client.Role}'s character window shows no '+' button for strength");
        }

        while (strength < requiredStrength)
        {
            var before = strength;
            var remaining = requiredStrength - strength;
            for (var i = 0; i < remaining; i++)
            {
                await client.ClickElementAsync("character.stat.strength");
            }

            (strength, points) = await WaitForStrengthProgressAsync(client, before, requiredStrength);
            Expect.That(
                strength > before,
                $"clicking character.stat.strength left strength unchanged at {strength} ({points} points remaining)");
        }

        await Keys.PressUntilAsync(
            context,
            client,
            "c",
            async () => !(await client.OpenWindowsAsync()).Contains("character"),
            $"the {client.Role}'s character window did not close");
    }

    private static async Task<(int Strength, int Points)> WaitForStrengthProgressAsync(GameClient client, int before, int target)
    {
        var deadline = DateTime.UtcNow + ServerAnswer;
        var lastChanged = DateTime.UtcNow;
        var best = await StatStateAsync(client);
        while (best.Strength < target && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(150));
            var current = await StatStateAsync(client);
            if (current.Strength > best.Strength)
            {
                best = current;
                lastChanged = DateTime.UtcNow;
                continue;
            }

            // If some clicks already applied and no more server updates arrive for 1 s, top up the remaining points.
            if (best.Strength > before && DateTime.UtcNow - lastChanged >= TimeSpan.FromSeconds(1))
            {
                break;
            }
        }

        return best;
    }

    private static async Task<(int Strength, int Points)> StatStateAsync(GameClient client)
    {
        var state = await client.StateAsync();
        return (
            state.GetProperty("stats").GetProperty("strength").GetInt32(),
            state.GetProperty("level_up_points").GetInt32());
    }

    private static async Task<int> MoveBootsToBagAsync(GameClient client, ItemEntry boots)
    {
        var state = await client.StateAsync();
        var used = ItemSlots.Of(state, "inventory")
            .SelectMany(entry => ItemSlots.Squares(entry.Slot, entry.Width, entry.Height, ItemSlots.InventoryColumns))
            .ToHashSet();
        var bagSlot = ItemSlots.FreeArea(used, boots.Width, boots.Height, ItemSlots.InventoryColumns, ItemSlots.InventoryRows, ItemSlots.FirstInventorySlot)
                      ?? throw new ScenarioFailedException($"the inventory has no free {boots.Width}x{boots.Height} area for '{boots.Name}'");

        await client.ClickSlotAsync("equipment", BootsSlot);
        await client.DropOnAreaAsync("inventory", bagSlot, boots.Width, boots.Height, ItemSlots.InventoryColumns);
        await Expect.EventuallyAsync(
            async () => await ItemAtAsync(client, "equipment", BootsSlot) is null
                        && (await ItemAtAsync(client, "inventory", bagSlot))?.Name == boots.Name,
            ServerAnswer,
            $"'{boots.Name}' did not move from slot {BootsSlot} into inventory slot {bagSlot}");
        return bagSlot;
    }

    private static async Task EquipBootsFromBagAsync(GameClient client, string bootsName, int bagSlot)
    {
        await client.ClickSlotAsync("inventory", bagSlot, "right");
        await Expect.EventuallyAsync(
            async () => (await ItemAtAsync(client, "equipment", BootsSlot))?.Name == bootsName
                        && await ItemAtAsync(client, "inventory", bagSlot) is null,
            ServerAnswer,
            $"right-clicking '{bootsName}' in inventory slot {bagSlot} did not re-equip slot {BootsSlot}");
    }

    private static async Task ExpectDurabilityAsync(GameClient client, string list, int slot, int maxDurability)
    {
        var durability = -1;
        await Expect.EventuallyAsync(
            async () =>
            {
                var item = await ItemAtAsync(client, list, slot);
                durability = item?.Durability ?? -1;
                return durability == maxDurability;
            },
            ServerAnswer,
            () => $"{list} slot {slot} has {durability} durability after the repair, not {maxDurability}");
    }

    private static async Task ExpectExactChargeAsync(ScenarioContext context, GameClient client, long zenBefore, long expectedPrice, string what)
    {
        Expect.That(expectedPrice > 0, $"repairing {what} showed a non-positive price ({expectedPrice})");
        long actualCost = 0;
        await Expect.EventuallyAsync(
            async () =>
            {
                actualCost = zenBefore - await client.ZenAsync();
                return actualCost == expectedPrice;
            },
            ServerAnswer,
            () => $"repairing {what} charged {actualCost:N0} zen, expected {expectedPrice:N0}");
        context.Note($"repairing {what} charged exact displayed price: {actualCost:N0} zen");
    }

    // Matches ItemPriceCalculator.CalculateRepairPrice / RoundPrice: the unrounded float
    // cost can be anywhere in [npcPrice, npcPrice + step) before RoundPrice(npcPrice).
    private static void ExpectSelfRepairSurcharge(ScenarioContext context, long npcPrice, long selfPrice, string itemName)
    {
        var step = npcPrice >= 1000 ? 100L : (npcPrice >= 100 ? 10L : 1L);
        var minExpected = RoundPrice((long)(npcPrice * 2.5d));
        var maxExpected = RoundPrice((long)Math.BitDecrement((npcPrice + step) * 2.5d));
        Expect.That(
            selfPrice >= minExpected && selfPrice <= maxExpected,
            $"self-repair price of '{itemName}' ({selfPrice:N0}) does not match 2.5x NPC price ({npcPrice:N0}, expected [{minExpected:N0}..{maxExpected:N0}])");
        context.Note($"'{itemName}' repair prices: self {selfPrice:N0} zen vs NPC {npcPrice:N0} zen (2.5x verified)");
    }

    private static long RoundPrice(long price)
    {
        if (price >= 1000)
        {
            return price / 100 * 100;
        }

        if (price >= 100)
        {
            return price / 10 * 10;
        }

        return price;
    }
}
