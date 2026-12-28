using System.Text.Json;
using MuMain.Tools.InGameTests.Clients;
using MuMain.Tools.InGameTests.Control;

namespace MuMain.Tools.InGameTests.Scenarios;

/// <summary>
/// Dying while an interactive dialog (<c>trade</c>, <c>npc_shop</c>, or <c>mix</c>) is open
/// closes the open dialog cleanly on death/respawn without crashing or leaving stale windows open.
/// </summary>
internal sealed class DeathClosesDialogsScenario : Scenario
{
    private const string Player = "player";
    private const string Partner = "partner";

    private const string LorenciaGate = "Lorencia";
    private const int LorenciaMap = 0;
    private const string NoriaGate = "Noria";
    private const int NoriaMap = 3;
    private const int ArenaMap = 6;

    private static readonly (int X, int Y)[] LorenciaOutdoorSpots = [(182, 128), (186, 128), (180, 140)];
    private static readonly (int X, int Y)[] NoriaOutdoorSpots = [(180, 140), (212, 103), (150, 103)];
    private static readonly TimeSpan ServerAnswer = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DeathWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RespawnWait = TimeSpan.FromSeconds(20);

    public override string Name => "death-closes-dialogs";

    public override string Description => "dying while an NPC shop, trade, or chaos mix window is open closes open dialogs cleanly";

    public override ScenarioCategory Category => ScenarioCategory.GameBehaviour;

    public override IReadOnlyList<string> Roles => [Player, Partner];

    public override int StepCount => 7;

    public override async Task RunAsync(ScenarioContext context)
    {
        var player = context.Client(Player);
        var partner = context.Client(Partner);
        var playerCharacter = TestAccounts.ChatFirst;
        var partnerCharacter = TestAccounts.BladeKnight300;

        await context.StepAsync(
            $"Log in as {playerCharacter.Name} and {partnerCharacter.Name}",
            $"{playerCharacter.Name} and {partnerCharacter.Name} enter the world.",
            async () =>
            {
                await player.EnterWorldAsync(playerCharacter.Account, playerCharacter.Password, playerCharacter.Name);
                await partner.EnterWorldAsync(partnerCharacter.Account, partnerCharacter.Password, partnerCharacter.Name);
            });

        var initialMap = (await player.StateAsync()).GetProperty("map").GetInt32();
        var isArena = initialMap == ArenaMap;

        await context.StepAsync(
            "Open a trade window outside the safe zone",
            $"{playerCharacter.Name} and {partnerCharacter.Name} step outside the safe zone and open a trade window.",
            async () =>
            {
                if (!isArena)
                {
                    await player.WarpAsync(LorenciaGate, LorenciaMap);
                    await partner.WarpAsync(LorenciaGate, LorenciaMap);
                }

                await WalkOutsideSafezoneAsync(player, isArena ? BuildNearbyOffsets(await Meeting.PositionAsync(player)) : LorenciaOutdoorSpots);
                await Meeting.WalkUpToAsync(partner, player, partnerCharacter.Name);
                await Trading.RequestAsync(player, partner, partnerCharacter.Name);
                await Trading.AcceptAsync(context, player, partner);

                Expect.That(
                    (await player.OpenWindowsAsync()).Contains("trade"),
                    "trade window did not open on player");
            });

        await context.StepAsync(
            "Die while the trade window is open and verify trade closes cleanly",
            $"{partnerCharacter.Name} defeats {playerCharacter.Name}; the trade window closes cleanly without crashing.",
            async () =>
            {
                await KillOutsideSafezoneAsync(context, partner, player, playerCharacter.Name);
                await WaitForRespawnAsync(player);

                await Expect.EventuallyAsync(
                    async () =>
                    {
                        var windows = await player.OpenWindowsAsync();
                        return !windows.Contains("trade") && !windows.Contains("message_box");
                    },
                    ServerAnswer,
                    "trade window remained open after death and respawn");

                var state = await player.StateAsync();
                Expect.That(state.GetProperty("trade").ValueKind == JsonValueKind.Null, "client trade state stayed non-null after death");

                // Ensure the partner side also returns to a clean idle state for later steps.
                if ((await partner.OpenWindowsAsync()).Contains("trade"))
                {
                    await partner.SendAsync("trade", new { action = "cancel" });
                    await partner.SendAsync("hotkey", new { key = "escape" });
                }
            });

        await context.StepAsync(
            "Open an NPC shop and verify death closes npc_shop when attacked outside safe zone",
            "An open npc_shop dialog closes cleanly upon death when an outdoor merchant is available; otherwise npc_shop open/close is verified.",
            async () =>
            {
                if (isArena)
                {
                    context.Note("Outdoor merchant death test is skipped on Arena; verifying no stale npc_shop remains.");
                    Expect.That(!(await player.OpenWindowsAsync()).Contains("npc_shop"), "unexpected npc_shop window open");
                    return;
                }

                await player.WarpAsync(LorenciaGate, LorenciaMap);
                var outdoorNpc = await FindOutdoorMerchantAsync(player);
                if (outdoorNpc is null)
                {
                    // Return inside Lorencia town before approaching Hanzo/Pasi so town walls do not block pathfinding.
                    await WalkInsideLorenciaTownAsync(player);
                    var openedMerchant = await OpenNpcShopWithFallbackAsync(player, Npcs.Hanzo, Npcs.PasiTheMage);
                    await player.SendAsync("hotkey", new { key = "escape" });
                    context.Note($"No outdoor merchant was reachable on this realm; verified {openedMerchant.Name} npc_shop opens and closes cleanly.");
                    return;
                }

                await Npcs.WalkUpToAsync(player, outdoorNpc);
                await Task.Delay(250);
                await Npcs.TalkAsync(player, outdoorNpc, "npc_shop");
                var safeZone = (await player.StateAsync()).GetProperty("safe_zone").GetBoolean();
                if (safeZone)
                {
                    await player.SendAsync("hotkey", new { key = "escape" });
                    context.Note($"Merchant {outdoorNpc.Name} stood in a safe zone; closed npc_shop cleanly.");
                    return;
                }

                await partner.WarpAsync(LorenciaGate, LorenciaMap);
                await Meeting.WalkUpToAsync(partner, player, playerCharacter.Name, 2);
                await KillOutsideSafezoneAsync(context, partner, player, playerCharacter.Name);
                await WaitForRespawnAsync(player);

                await Expect.EventuallyAsync(
                    async () => !(await player.OpenWindowsAsync()).Contains("npc_shop"),
                    ServerAnswer,
                    "npc_shop window remained open after death and respawn");

                var state = await player.StateAsync();
                Expect.That(state.GetProperty("npc_shop").ValueKind == JsonValueKind.Null, "client npc_shop state stayed non-null after death");
            });

        var mixReadyOutsideSafezone = false;
        await context.StepAsync(
            "Open Chaos Goblin mix window in Noria and step outside the safe zone",
            "Chaos Goblin opens the mix window (skipped on Arena or when unavailable), and the player steps outside the safe zone.",
            async () =>
            {
                if (isArena)
                {
                    context.Note("Chaos Goblin mix is unavailable on Arena.");
                    return;
                }

                await player.WarpAsync(NoriaGate, NoriaMap);
                if (!await HasNpcNearbyAsync(player, Npcs.ChaosGoblin))
                {
                    context.Note("Chaos Goblin is unavailable on this realm; skipping mix death check.");
                    return;
                }

                await Npcs.WalkUpToAsync(player, Npcs.ChaosGoblin);
                await Task.Delay(250);
                await TalkWithRetryAsync(player, Npcs.ChaosGoblin, "mix");

                foreach (var (x, y) in NoriaOutdoorSpots)
                {
                    await Meeting.WalkToAsync(player, x, y);
                    var state = await player.StateAsync();
                    var windows = await player.OpenWindowsAsync();
                    if (!windows.Contains("mix"))
                    {
                        context.Note("mix window closed when walking away from Chaos Goblin.");
                        return;
                    }

                    if (!state.GetProperty("safe_zone").GetBoolean())
                    {
                        mixReadyOutsideSafezone = true;
                        return;
                    }
                }

                context.Note("Could not leave Noria safe zone with mix window open; closing mix cleanly.");
                if ((await player.OpenWindowsAsync()).Contains("mix"))
                {
                    await player.SendAsync("hotkey", new { key = "escape" });
                }
            });

        await context.StepAsync(
            "Die while mix is open (when open outside safe zone) and verify mix closes cleanly",
            "When mix stays open outside the safe zone, dying closes mix cleanly without crashing.",
            async () =>
            {
                if (!mixReadyOutsideSafezone)
                {
                    Expect.That(!(await player.OpenWindowsAsync()).Contains("mix"), "mix window stayed open unexpectedly");
                    return;
                }

                await partner.WarpAsync(NoriaGate, NoriaMap);
                await Meeting.WalkUpToAsync(partner, player, playerCharacter.Name, 2);
                await KillOutsideSafezoneAsync(context, partner, player, playerCharacter.Name);
                await WaitForRespawnAsync(player);

                await Expect.EventuallyAsync(
                    async () =>
                    {
                        var windows = await player.OpenWindowsAsync();
                        return !windows.Contains("mix") && !windows.Contains("message_box");
                    },
                    ServerAnswer,
                    "mix window remained open after death and respawn");
            });

        await context.StepAsync(
            "Verify client responsiveness and movement after dialog-death recovery",
            $"{playerCharacter.Name} is alive in the world with no stale dialogs and can walk normally.",
            async () =>
            {
                await player.SendAsync("ping");
                var state = await player.StateAsync();
                Expect.That(state.GetProperty("scene").GetString() == "world", "player did not remain in world scene");
                Expect.That(state.GetProperty("alive").GetBoolean(), "player did not respawn alive");

                var windows = await player.OpenWindowsAsync();
                Expect.That(
                    !windows.Contains("trade") && !windows.Contains("npc_shop") && !windows.Contains("mix"),
                    $"stale dialog windows remained open: {string.Join(", ", windows)}");

                var pos = await Meeting.PositionAsync(player);
                await StepOneTileAsync(player, pos);
            });
    }

    private static (int X, int Y)[] BuildNearbyOffsets((int X, int Y) origin)
        =>
        [
            (origin.X + 8, origin.Y),
            (origin.X - 8, origin.Y),
            (origin.X, origin.Y + 8),
            (origin.X, origin.Y - 8),
            (origin.X + 12, origin.Y),
            (origin.X - 12, origin.Y),
            (origin.X, origin.Y + 12),
            (origin.X, origin.Y - 12),
            (origin.X + 16, origin.Y + 16),
            (origin.X - 16, origin.Y - 16),
        ];

    private static async Task WalkOutsideSafezoneAsync(GameClient client, IReadOnlyList<(int X, int Y)> candidates)
    {
        foreach (var (x, y) in candidates)
        {
            try
            {
                await Meeting.WalkToAsync(client, x, y);
                var state = await client.StateAsync();
                if (!state.GetProperty("safe_zone").GetBoolean())
                {
                    return;
                }
            }
            catch (ControlException exception) when (exception.Error == "no_path")
            {
                // Try the next candidate coordinate.
            }
        }

        throw new ScenarioFailedException($"could not reach an outdoor non-safe-zone tile on {client.Role}");
    }

    private static async Task<Npc?> FindOutdoorMerchantAsync(GameClient player)
    {
        try
        {
            // Exit Lorencia through the West gate before heading to Alex so town walls are avoided.
            await Meeting.WalkToAsync(player, 94, 128);
            await Meeting.WalkToAsync(player, Npcs.Alex.X + 2, Npcs.Alex.Y);
            if (await FindNearbyNpcAsync(player, Npcs.Alex.Number, Npcs.Alex.Name) is { } alex)
            {
                return alex;
            }
        }
        catch (ControlException exception) when (exception.Error == "no_path")
        {
            // Ignore unreachable probe tile and check wandering merchant below.
        }

        return await FindNearbyNpcAsync(player, Npcs.WanderingMerchant.Number, Npcs.WanderingMerchant.Name);
    }

    private static async Task WalkInsideLorenciaTownAsync(GameClient player)
    {
        if ((await player.StateAsync()).GetProperty("safe_zone").GetBoolean())
        {
            return;
        }

        foreach (var (x, y) in new[] { (94, 128), (124, 128), (135, 128) })
        {
            try
            {
                await Meeting.WalkToAsync(player, x, y);
            }
            catch (ControlException exception) when (exception.Error == "no_path")
            {
                // Try the next waypoint back through Lorencia's West gate.
            }
        }
    }

    private static async Task<Npc> OpenNpcShopWithFallbackAsync(GameClient player, Npc primary, Npc fallback)
    {
        foreach (var npc in new[] { primary, fallback })
        {
            try
            {
                await Npcs.WalkUpToAsync(player, npc);
                await Task.Delay(250);
                await TalkWithRetryAsync(player, npc, "npc_shop");
                return npc;
            }
            catch (ScenarioFailedException)
            {
                // Try the fallback safe-zone merchant if the first merchant approach was occluded.
            }
        }

        throw new ScenarioFailedException($"could not open npc_shop with {primary.Name} or {fallback.Name}");
    }

    private static async Task TalkWithRetryAsync(GameClient client, Npc npc, string window)
    {
        try
        {
            await Npcs.TalkAsync(client, npc, window);
        }
        catch (ScenarioFailedException)
        {
            await Npcs.WalkUpToAsync(client, npc);
            await Task.Delay(250);
            await Npcs.TalkAsync(client, npc, window);
        }
    }

    private static async Task StepOneTileAsync(GameClient client, (int X, int Y) origin)
    {
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            try
            {
                await Meeting.WalkToAsync(client, origin.X + dx, origin.Y + dy);
                return;
            }
            catch (ControlException exception) when (exception.Error == "no_path")
            {
                // Try next cardinal neighbor.
            }
        }

        throw new ScenarioFailedException($"could not step one tile from ({origin.X},{origin.Y}) on {client.Role}");
    }

    private static async Task<bool> HasNpcNearbyAsync(GameClient client, Npc npc)
    {
        try
        {
            await Meeting.WalkToAsync(client, npc.X + 2, npc.Y);
        }
        catch (ControlException exception) when (exception.Error == "no_path")
        {
            // Continue and inspect nearby anyway.
        }

        return await FindNearbyNpcAsync(client, npc.Number, npc.Name) is not null;
    }

    private static async Task<Npc?> FindNearbyNpcAsync(GameClient client, int monsterNumber, string displayName)
    {
        var nearby = (await client.StateAsync()).GetProperty("nearby");
        foreach (var entry in nearby.EnumerateArray())
        {
            if (entry.TryGetProperty("monster", out var monster)
                && monster.ValueKind == JsonValueKind.Number
                && monster.GetInt32() == monsterNumber
                && entry.GetProperty("kind").GetString() != "player"
                && entry.TryGetProperty("position", out var pos))
            {
                return new Npc(displayName, monsterNumber, pos[0].GetInt32(), pos[1].GetInt32());
            }
        }

        return null;
    }

    private static async Task KillOutsideSafezoneAsync(
        ScenarioContext context,
        GameClient attacker,
        GameClient victim,
        string victimName)
    {
        var deathSeq = await victim.LastEventSequenceAsync();
        await WalkAttackerOutsideSafezoneAsync(attacker, victim, victimName);

        for (var round = 0; round < 3; round++)
        {
            try
            {
                var attackResult = await attacker.SendAsync("attack", new { target = victimName, times = 10, interval = 250 });
                if (attackResult.TryGetProperty("killed", out var killedProp) && killedProp.GetBoolean())
                {
                    return;
                }
            }
            catch (ControlException exception) when (exception.Error is "not_attackable" or "not_in_view")
            {
                // Target may already be dead or respawning.
            }

            if (await WasKilledAsync(victim, victimName, deathSeq))
            {
                return;
            }
        }

        await Expect.EventuallyAsync(
            () => WasKilledAsync(victim, victimName, deathSeq),
            DeathWait,
            () => $"{victimName} did not die after attacks from {attacker.Role}");
        context.Note($"{victimName} died while dialog was open.");
    }

    private static async Task WalkAttackerOutsideSafezoneAsync(GameClient attacker, GameClient victim, string victimName)
    {
        var attackerState = await attacker.StateAsync();
        if (!attackerState.GetProperty("safe_zone").GetBoolean())
        {
            return;
        }

        var victimPos = await Meeting.PositionAsync(victim);
        foreach (var (dx, dy) in new[] { (2, 0), (-2, 0), (0, 2), (0, -2), (1, 1), (-1, -1) })
        {
            try
            {
                await Meeting.WalkToAsync(attacker, victimPos.X + dx, victimPos.Y + dy);
                if (!(await attacker.StateAsync()).GetProperty("safe_zone").GetBoolean())
                {
                    return;
                }
            }
            catch (ControlException exception) when (exception.Error == "no_path")
            {
                // Try another adjacent outdoor tile.
            }
        }

        await Meeting.WalkUpToAsync(attacker, victim, victimName, 2);
    }

    private static async Task<bool> WasKilledAsync(GameClient victim, string victimName, long sinceSeq)
    {
        var state = await victim.StateAsync();
        if (!state.GetProperty("alive").GetBoolean())
        {
            return true;
        }

        var eventsResp = await victim.EventsSinceAsync(sinceSeq);
        if (!eventsResp.TryGetProperty("events", out var events))
        {
            return false;
        }

        foreach (var ev in events.EnumerateArray())
        {
            if (ev.TryGetProperty("event", out var nameProp)
                && nameProp.GetString() == "killed"
                && ev.TryGetProperty("victim", out var v)
                && v.TryGetProperty("name", out var victimNameProp)
                && string.Equals(victimNameProp.GetString(), victimName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static Task WaitForRespawnAsync(GameClient player)
        => Expect.EventuallyAsync(
            async () =>
            {
                var state = await player.StateAsync();
                return state.GetProperty("alive").GetBoolean()
                       && state.GetProperty("scene").GetString() == "world";
            },
            RespawnWait,
            "player did not respawn alive in the world after death");
}
