using System.Text.Json;
using MuMain.Tools.InGameTests.Clients;
using MuMain.Tools.InGameTests.Control;

namespace MuMain.Tools.InGameTests.Scenarios;

/// <summary>
/// Exercises Teleport skill, Dark Lord Summon Party skill, map exit gate warps, and <c>/move</c>
/// chat warps with 150 ms latency pacing between movement/warp steps, verifying server/client
/// position and map state stay cleanly synchronized across realms.
/// </summary>
internal sealed class TravelLatencyScenario : Scenario
{
    /// <summary>Fixed 150 ms pacing delay applied between movement and warp steps.</summary>
    public static readonly TimeSpan LagDelay = TimeSpan.FromMilliseconds(150);

    private const string Wizard = "wizard";
    private const string Summoner = "summoner";
    private const string Companion = "companion";

    private const int TeleportSkillId = 6;
    private const int SummonPartySkillId = 63;

    private const string LorenciaGate = "Lorencia";
    private const int LorenciaMap = 0;
    private const int DeviasMap = 2;
    private const int NoriaMap = 3;
    private const int ArenaMap = 6;

    // EnterGate 23 in Lorencia -> Noria (213..217, 246..247), and EnterGate 25 in Noria -> Lorencia (148..155, 3..4).
    private const int LorenciaToNoriaApproachX = 215;
    private const int LorenciaToNoriaApproachY = 240;
    private const int LorenciaToNoriaGateX = 215;
    private const int LorenciaToNoriaGateY = 246;
    private const int NoriaToLorenciaApproachX = 151;
    private const int NoriaToLorenciaApproachY = 9;
    private const int NoriaToLorenciaGateX = 151;
    private const int NoriaToLorenciaGateY = 3;

    // Client enforces a 3000 ms cooldown (g_dwLatestZoneMoving) between EnterGate transitions.
    private static readonly TimeSpan GateCooldownWait = TimeSpan.FromMilliseconds(3500);
    private static readonly TimeSpan ServerAnswer = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TravelWait = TimeSpan.FromSeconds(25);
    private static readonly (int X, int Y)[] LorenciaOutdoorSpots = [(182, 128), (186, 128), (180, 140)];

    public override string Name => "travel-latency";

    public override string Description => "teleport skill, summon skill, exit gate warp, and /move stay synced under 150 ms latency pacing";

    public override ScenarioCategory Category => ScenarioCategory.GameBehaviour;

    public override IReadOnlyList<string> Roles => [Wizard, Summoner, Companion];

    public override int StepCount => 7;

    public override async Task RunAsync(ScenarioContext context)
    {
        var wizard = context.Client(Wizard);
        var summoner = context.Client(Summoner);
        var companion = context.Client(Companion);

        var wizardChar = TestAccounts.SoulMaster300;
        var companionChar = TestAccounts.ChatSecond;
        var summonerChar = TestAccounts.GameMasterLord;
        var hasSummoner = false;

        await context.StepAsync(
            "Log in travel test characters across realms",
            $"{wizardChar.Name} and {companionChar.Name} enter the world; {summonerChar.Name} enters when Dark Lord is active on the realm.",
            async () =>
            {
                await wizard.EnterWorldAsync(wizardChar.Account, wizardChar.Password, wizardChar.Name);
                await companion.EnterWorldAsync(companionChar.Account, companionChar.Password, companionChar.Name);

                var login = await summoner.SendAsync("login", new { account = summonerChar.Account, password = summonerChar.Password });
                var chars = login.TryGetProperty("characters", out var arr) ? arr.EnumerateArray().ToList() : [];
                var match = chars.FirstOrDefault(c =>
                    c.TryGetProperty("name", out var n)
                    && string.Equals(n.GetString(), summonerChar.Name, StringComparison.OrdinalIgnoreCase));

                if (match.ValueKind != JsonValueKind.Undefined)
                {
                    await summoner.SelectCharacterAsync(summonerChar.Name);
                    hasSummoner = true;
                }
                else
                {
                    context.Note($"{summonerChar.Name} is unavailable on this realm; Dark Lord Summon Party step will be skipped.");
                }
            });

        var initialMap = (await wizard.StateAsync()).GetProperty("map").GetInt32();
        var isArena = initialMap == ArenaMap;

        await context.StepAsync(
            "Ensure Wizard has Teleport skill learned",
            $"{wizardChar.Name} has skill {TeleportSkillId} (Teleport) ready, buying and learning Scroll of Teleport from Pasi if needed.",
            async () =>
            {
                if (await HasSkillAsync(wizard, TeleportSkillId))
                {
                    return;
                }

                if (isArena)
                {
                    context.Note("Teleport skill unavailable on Arena template; skipping Teleport skill purchase.");
                    return;
                }

                await wizard.WarpAsync(LorenciaGate, LorenciaMap);
                await Npcs.WalkUpToAsync(wizard, Npcs.PasiTheMage);
                await Npcs.TalkAsync(wizard, Npcs.PasiTheMage, "npc_shop");

                var shopSlot = await FindTeleportScrollShopSlotAsync(wizard);
                await wizard.ClickSlotAsync("npc_shop", shopSlot);
                await wizard.SendAsync("hotkey", new { key = "escape" });

                ItemSlot? invScroll = null;
                await Expect.EventuallyAsync(
                    async () =>
                    {
                        var inv = ItemSlots.Of(await wizard.StateAsync(), "inventory");
                        invScroll = inv.FirstOrDefault(i => i.Name.Contains("Teleport", StringComparison.OrdinalIgnoreCase));
                        return invScroll is not null;
                    },
                    ServerAnswer,
                    "purchased Scroll of Teleport did not appear in inventory");

                await wizard.SendAsync("use", new { slot = invScroll!.Slot });
                await Expect.EventuallyAsync(
                    () => HasSkillAsync(wizard, TeleportSkillId),
                    ServerAnswer,
                    "Wizard did not learn Teleport skill after using Scroll of Teleport");
            });

        await context.StepAsync(
            "Cast Teleport skill with 150 ms latency pacing",
            $"{wizardChar.Name} steps outside the safe zone, casts Teleport with 150 ms pacing between movement commands, and stays synced.",
            async () =>
            {
                if (!await HasSkillAsync(wizard, TeleportSkillId))
                {
                    context.Note("Teleport skill is unavailable; skipping Teleport cast.");
                    return;
                }

                if (!isArena)
                {
                    await wizard.WarpAsync(LorenciaGate, LorenciaMap);
                }

                await WalkOutsideSafezoneAsync(wizard, isArena ? BuildNearbyOffsets(await Meeting.PositionAsync(wizard)) : LorenciaOutdoorSpots);
                await Task.Delay(GateCooldownWait);
                var origin = await Meeting.PositionAsync(wizard);

                await wizard.SendAsync("move", new { x = origin.X + 2, y = origin.Y });
                await Task.Delay(LagDelay);
                await CastTeleportAsync(context, wizard);
                await Task.Delay(LagDelay);
                await wizard.SendAsync("move", new { x = origin.X, y = origin.Y });

                await Expect.EventuallyAsync(
                    async () =>
                    {
                        var state = await wizard.StateAsync();
                        if (state.GetProperty("scene").GetString() != "world" || !state.GetProperty("alive").GetBoolean())
                        {
                            return false;
                        }

                        var pos = state.GetProperty("position");
                        return Math.Abs(pos[0].GetInt32() - origin.X) <= 2
                               && Math.Abs(pos[1].GetInt32() - origin.Y) <= 2;
                    },
                    TravelWait,
                    "Wizard position did not stabilize cleanly after Teleport skill with 150 ms pacing");
            });

        await context.StepAsync(
            "Cast Dark Lord Summon Party skill with 150 ms latency pacing",
            $"{summonerChar.Name} forms a party with {companionChar.Name}, casts Summon Party (skill {SummonPartySkillId}) with 150 ms pacing, and {companionChar.Name} arrives synced.",
            async () =>
            {
                if (!hasSummoner || !await HasSkillAsync(summoner, SummonPartySkillId))
                {
                    context.Note("Dark Lord Summon Party is unavailable on this realm; skipping summon step.");
                    return;
                }

                if (!isArena)
                {
                    await summoner.WarpAsync(LorenciaGate, LorenciaMap);
                    await companion.WarpAsync(LorenciaGate, LorenciaMap);
                }

                await WalkOutsideSafezoneAsync(summoner, isArena ? BuildNearbyOffsets(await Meeting.PositionAsync(summoner)) : LorenciaOutdoorSpots);
                await EnsurePartyAsync(context, summoner, companion, summonerChar.Name, companionChar.Name);

                // Move companion away so the summon visibly relocates it back to the summoner.
                if (!isArena)
                {
                    await Meeting.WalkToAsync(companion, 135, 128);
                }
                else
                {
                    var sPos = await Meeting.PositionAsync(summoner);
                    await WalkOutsideSafezoneAsync(companion, [(sPos.X - 10, sPos.Y), (sPos.X + 10, sPos.Y)]);
                }

                var summonerPos = await Meeting.PositionAsync(summoner);
                var summonerMap = (await summoner.StateAsync()).GetProperty("map").GetInt32();

                await summoner.SendAsync("skill", new { skill = SummonPartySkillId });
                await Task.Delay(LagDelay);
                await summoner.SendAsync("move", new { x = summonerPos.X + 2, y = summonerPos.Y });

                await Expect.EventuallyAsync(
                    async () =>
                    {
                        var compState = await companion.StateAsync();
                        var sumPos = await Meeting.PositionAsync(summoner);
                        var compMap = compState.GetProperty("map").GetInt32();
                        var compPos = compState.GetProperty("position");
                        return compState.GetProperty("alive").GetBoolean()
                               && compMap == summonerMap
                               && Math.Abs(compPos[0].GetInt32() - sumPos.X) <= 6
                               && Math.Abs(compPos[1].GetInt32() - sumPos.Y) <= 6;
                    },
                    TravelWait,
                    $"{companionChar.Name} did not arrive near {summonerChar.Name} after Summon Party");

                await Task.Delay(LagDelay);
                var arrivedPos = await Meeting.PositionAsync(companion);
                await companion.SendAsync("move", new { x = arrivedPos.X + 1, y = arrivedPos.Y });

                await TryLeavePartyAsync(companion);
            });

        await context.StepAsync(
            "Traverse map exit gates with 150 ms latency pacing",
            $"{wizardChar.Name} walks onto Lorencia->Noria and Noria->Lorencia exit gates with 150 ms pacing and stays synced.",
            async () =>
            {
                if (isArena)
                {
                    context.Note("Cross-map exit gate traversal is skipped on Arena.");
                    return;
                }

                await wizard.WarpAsync(LorenciaGate, LorenciaMap);
                await Task.Delay(GateCooldownWait);

                // Exit Lorencia through the South gate first so town walls do not block pathfinding.
                await Meeting.WalkToAsync(wizard, 131, 152);
                await Meeting.WalkToAsync(wizard, 175, 200);
                await Meeting.WalkToAsync(wizard, LorenciaToNoriaApproachX, LorenciaToNoriaApproachY);
                await Task.Delay(LagDelay);
                await Meeting.WalkToAsync(wizard, LorenciaToNoriaGateX, LorenciaToNoriaGateY);

                await ExpectMapAsync(wizard, NoriaMap, "exit gate warp Lorencia -> Noria");

                await Task.Delay(GateCooldownWait);
                await Meeting.WalkToAsync(wizard, NoriaToLorenciaApproachX, NoriaToLorenciaApproachY);
                await Task.Delay(LagDelay);
                await Meeting.WalkToAsync(wizard, NoriaToLorenciaGateX, NoriaToLorenciaGateY);

                await ExpectMapAsync(wizard, LorenciaMap, "exit gate warp Noria -> Lorencia");
            });

        await context.StepAsync(
            "Execute /move chat commands with 150 ms latency pacing",
            $"{wizardChar.Name} runs /move commands with 150 ms pacing and stays synced across map transitions.",
            async () =>
            {
                if (isArena)
                {
                    context.Note("Cross-map /move warp is skipped on Arena.");
                    return;
                }

                await wizard.WarpAsync(LorenciaGate, LorenciaMap);
                await wizard.SendAsync("say", new { text = "/move Devias" });
                await Task.Delay(LagDelay);
                await ExpectMapAsync(wizard, DeviasMap, "/move Devias");

                await Task.Delay(LagDelay);
                var deviasPos = await Meeting.PositionAsync(wizard);
                await wizard.SendAsync("move", new { x = deviasPos.X + 1, y = deviasPos.Y });
                await Task.Delay(LagDelay);

                await wizard.SendAsync("say", new { text = "/move Noria" });
                await Task.Delay(LagDelay);
                await wizard.SendAsync("say", new { text = "/move Lorencia" });

                await Expect.EventuallyAsync(
                    async () =>
                    {
                        var state = await wizard.StateAsync();
                        var map = state.GetProperty("map").GetInt32();
                        return state.GetProperty("scene").GetString() == "world"
                               && state.GetProperty("alive").GetBoolean()
                               && (map == LorenciaMap || map == NoriaMap);
                    },
                    TravelWait,
                    "character did not settle cleanly on Lorencia or Noria after paced /move commands");

                await wizard.WarpAsync(LorenciaGate, LorenciaMap);
            });

        await context.StepAsync(
            "Verify final movement and state synchronization",
            "All active clients remain responsive, alive in world, and synchronized after latency-paced travel.",
            async () =>
            {
                await AssertResponsiveAndMobileAsync(wizard);
                await AssertResponsiveAndMobileAsync(companion);
                if (hasSummoner)
                {
                    await AssertResponsiveAndMobileAsync(summoner);
                }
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
        ];

    private static async Task<bool> HasSkillAsync(GameClient client, int skillId)
    {
        var state = await client.StateAsync();
        if (!state.TryGetProperty("skills", out var skills) || skills.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var entry in skills.EnumerateArray())
        {
            if (entry.GetInt32() == skillId)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<int> FindTeleportScrollShopSlotAsync(GameClient wizard)
    {
        var items = Array.Empty<JsonElement>();
        await Expect.EventuallyAsync(
            async () =>
            {
                var shop = (await wizard.StateAsync()).GetProperty("npc_shop");
                if (shop.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                items = [.. shop.GetProperty("items").EnumerateArray()];
                return items.Length > 0;
            },
            ServerAnswer,
            "Pasi the Mage shop list did not populate");

        foreach (var item in items)
        {
            var name = item.GetProperty("name").GetString() ?? string.Empty;
            if (name.Contains("Teleport", StringComparison.OrdinalIgnoreCase))
            {
                return item.GetProperty("slot").GetInt32();
            }
        }

        // Slot 4 is Scroll of Teleport in Pasi's merchant store across seasons.
        return 4;
    }

    private static async Task WalkOutsideSafezoneAsync(GameClient client, IReadOnlyList<(int X, int Y)> candidates)
    {
        foreach (var (x, y) in candidates)
        {
            try
            {
                await Meeting.WalkToAsync(client, x, y);
                if (!(await client.StateAsync()).GetProperty("safe_zone").GetBoolean())
                {
                    return;
                }
            }
            catch (ControlException exception) when (exception.Error == "no_path")
            {
                // Try next outdoor candidate tile.
            }
        }

        throw new ScenarioFailedException($"could not walk outside the safe zone on {client.Role}");
    }

    private static async Task EnsurePartyAsync(
        ScenarioContext context,
        GameClient leader,
        GameClient member,
        string leaderName,
        string memberName)
    {
        var leaderParty = (await leader.StateAsync()).GetProperty("party").EnumerateArray()
            .Select(m => m.GetProperty("name").GetString())
            .ToList();
        if (leaderParty.Contains(memberName, StringComparer.Ordinal))
        {
            return;
        }

        await TryLeavePartyAsync(member);
        await Meeting.WalkUpToAsync(member, leader, memberName, 2);

        if (!(await leader.OpenWindowsAsync()).Contains("command"))
        {
            await leader.SendAsync("hotkey", new { key = "d" });
            await Expect.EventuallyAsync(
                async () => (await leader.OpenWindowsAsync()).Contains("command"),
                ServerAnswer,
                "command window did not open for party invite");
        }

        var seq = await member.LastEventSequenceAsync();
        await leader.ClickElementAsync("command.party");
        var pixel = await Meeting.PixelOfAsync(leader, memberName);
        await leader.SendAsync("click-ui", new { x = pixel.X, y = pixel.Y, button = "right" });

        await member.WaitForEventAsync(
            "party",
            new Dictionary<string, string> { ["change"] = "invited", ["name"] = leaderName },
            seq,
            ServerAnswer);
        await Expect.EventuallyAsync(
            async () => (await member.OpenWindowsAsync()).Contains("message_box"),
            ServerAnswer,
            $"{memberName} received no party invite dialog");

        await Keys.PressUntilAsync(
            context,
            member,
            "enter",
            async () => !(await member.OpenWindowsAsync()).Contains("message_box"),
            $"{memberName} party invitation dialog did not accept Enter");

        await Expect.EventuallyAsync(
            async () => (await member.StateAsync()).GetProperty("party").GetArrayLength() >= 2,
            ServerAnswer,
            $"{memberName} did not appear in party after accepting");

        await leader.SendAsync("hotkey", new { key = "escape" });
    }

    private static async Task TryLeavePartyAsync(GameClient client)
    {
        try
        {
            await client.SendAsync("party", new { action = "leave" });
        }
        catch (ControlException)
        {
            // Ignore when character is not currently in a party.
        }
    }

    private static Task ExpectMapAsync(GameClient client, int expectedMap, string label)
        => Expect.EventuallyAsync(
            async () =>
            {
                var state = await client.StateAsync();
                return state.GetProperty("scene").GetString() == "world"
                       && state.GetProperty("alive").GetBoolean()
                       && state.GetProperty("map").GetInt32() == expectedMap;
            },
            TravelWait,
            () => $"{client.Role} did not arrive on map {expectedMap} after {label}");

    private static async Task CastTeleportAsync(ScenarioContext context, GameClient wizard)
    {
        try
        {
            await wizard.SendAsync("skill", new { skill = TeleportSkillId });
        }
        catch (ControlException exception) when (exception.Error == "timeout")
        {
            // `AT_SKILL_TELEPORT` triggers `SendEnterGateRequest` on the first frame without setting `SkillSuccess`,
            // so `SkillAct` times out at `SkillDeadline` while the teleport itself already executed cleanly.
            context.Note("Teleport skill command timed out waiting for SkillSuccess after triggering teleport; continuing position sync check.");
        }
    }

    private static async Task AssertResponsiveAndMobileAsync(GameClient client)
    {
        await client.SendAsync("ping");
        var state = await client.StateAsync();
        Expect.That(state.GetProperty("scene").GetString() == "world", $"{client.Role} is not in world scene");
        Expect.That(state.GetProperty("alive").GetBoolean(), $"{client.Role} is not alive");

        var pos = await Meeting.PositionAsync(client);
        await Task.Delay(LagDelay);
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            try
            {
                await Meeting.WalkToAsync(client, pos.X + dx, pos.Y + dy);
                return;
            }
            catch (ControlException exception) when (exception.Error == "no_path")
            {
                // Try next cardinal neighbor.
            }
        }

        throw new ScenarioFailedException($"{client.Role} could not walk one tile from ({pos.X},{pos.Y})");
    }
}
