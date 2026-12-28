using MuMain.Tools.InGameTests.Clients;
using MuMain.Tools.InGameTests.Control;

namespace MuMain.Tools.InGameTests.Scenarios;

/// <summary>
/// An NPC a scenario talks to: its English name for messages, its monster number, by which
/// <c>nearby</c> finds it (the client shows names in its own language), and where it stands.
/// </summary>
internal sealed record Npc(string Name, int Number, int X, int Y);

/// <summary>Walking up to NPCs and talking to them the way a player does: with a click on them.</summary>
internal static class Npcs
{
    /// <summary>Hanzo the Blacksmith in Lorencia: sells weapons and shields, and repairs.</summary>
    public static readonly Npc Hanzo = new("Hanzo the Blacksmith", 251, 116, 141);

    /// <summary>Pasi the Mage in Lorencia: sells wizard scrolls including Scroll of Teleport.</summary>
    public static readonly Npc PasiTheMage = new("Pasi the Mage", 254, 118, 113);

    /// <summary>Alex in Lorencia: merchant stationed outside the West gate on Season 6 and Season 9.</summary>
    public static readonly Npc Alex = new("Alex", 230, 62, 130);

    /// <summary>Wandering Merchant Martin in Lorencia: roams outside the West gate.</summary>
    public static readonly Npc WanderingMerchant = new("Wandering Merchant", 248, 6, 145);

    /// <summary>Safety Guardian in Lorencia: opens the vault.</summary>
    public static readonly Npc VaultKeeper = new("Safety Guardian", 240, 144, 113);

    /// <summary>Chaos Goblin in Noria: opens the chaos mix window.</summary>
    public static readonly Npc ChaosGoblin = new("Chaos Goblin", 238, 180, 103);

    /// <summary>Sevina the Priestess in Devias.</summary>
    public static readonly Npc Sevina = new("Sevina the Priestess", 235, 183, 32);

    /// <summary>Elf Soldier in Lorencia.</summary>
    public static readonly Npc ElfSoldier = new("Elf Soldier", 257, 130, 128);

    /// <summary>Guild Master in Devias.</summary>
    public static readonly Npc GuildMaster = new("Guild Master", 241, 215, 45);

    /// <summary>Messenger of Archangel (Blood Castle entry) in Devias.</summary>
    public static readonly Npc BloodCastleNpc = new("Messenger of Archangel", 232, 209, 27);

    private static readonly TimeSpan ServerAnswer = TimeSpan.FromSeconds(10);

    // Tiles around an NPC to stand on, nearest first: the NPC's own tile is taken.
    private static readonly (int X, int Y)[] Around =
        [(0, 2), (2, 0), (0, -2), (-2, 0), (2, 2), (-2, 2), (2, -2), (-2, -2), (0, 3), (3, 0), (0, -3), (-3, 0)];

    /// <summary>Walks to a free tile next to <paramref name="npc"/>.</summary>
    public static async Task WalkUpToAsync(GameClient client, Npc npc)
    {
        foreach (var (dx, dy) in Around)
        {
            try
            {
                await Meeting.WalkToAsync(client, npc.X + dx, npc.Y + dy);
                return;
            }
            catch (ControlException exception) when (exception.Error == "no_path")
            {
                // A wall or the NPC's counter; try the next tile.
            }
        }

        throw new ScenarioFailedException($"no tile next to {npc.Name} ({npc.Number}) at ({npc.X},{npc.Y}) can be walked to");
    }

    /// <summary>
    /// Talks to <paramref name="npc"/> with a left click on it, and waits for
    /// <paramref name="window"/> to open. The click goes to the pixel <c>nearby</c>
    /// reports, the middle of the box the mouse picks the NPC by.
    /// </summary>
    public static async Task TalkAsync(GameClient client, Npc npc, string window)
    {
        var pixel = await Meeting.PixelOfAsync(client, npc);
        await client.SendAsync("click-ui", new { x = pixel.X, y = pixel.Y, button = "left" });
        await Expect.EventuallyAsync(
            async () => (await client.OpenWindowsAsync()).Contains(window),
            ServerAnswer,
            $"a click on {npc.Name} ({npc.Number}) at ({pixel.X},{pixel.Y}) does not open the {window} window");
    }
}
