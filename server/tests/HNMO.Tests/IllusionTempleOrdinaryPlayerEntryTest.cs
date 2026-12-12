// <copyright file="IllusionTempleOrdinaryPlayerEntryTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.RemoteView.MiniGames;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// The entry of an ordinary player (not a game master) into the Illusion Temple, with the Season 6 data, the real
/// <see cref="IllusionTempleStartPlugIn"/> and the real <see cref="EnterMiniGameAction"/>: the Dark Lord of test300
/// (level 300, the 2nd temple, fee 4,000,000 Zen) asks to enter with the ticket slot left to the server (0xFF), as
/// the web game's Enter button does. The web game shows the refusal result (3) as "The admission and scroll levels do
/// not match."; events-instance.spec.ts covers a game master with a ticket.
/// </summary>
[TestFixture]
public class IllusionTempleOrdinaryPlayerEntryTest
{
    private const int TempleLevel = 2;
    private const short TempleMapNumber = 46;
    private const byte AnySlot = 0xFF;

    private InMemoryPersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the Season 6 data with its test accounts once.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDataAsync()
    {
        this._contextProvider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = this._contextProvider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>Without a ticket the player is refused: no warp, the bag and the Zen are unchanged.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithoutATicketThePlayerIsRefusedAsync()
    {
        var (player, _) = await this.EnterWorldWithOpenTempleAsync().ConfigureAwait(false);
        var before = Snapshot(player);

        await new EnterMiniGameAction().TryEnterMiniGameAsync(player, MiniGameType.IllusionTemple, TempleLevel, AnySlot).ConfigureAwait(false);

        AssertRefused(player, before, EnterResult.Failed);
        AssertToldTheTicketIsMissing(player);
    }

    /// <summary>
    /// With a ticket (Scroll of Blood) of another temple's level the player is refused with the result which the web game
    /// shows as "The admission and scroll levels do not match.": no warp, the ticket and the Zen stay.
    /// </summary>
    /// <param name="ticketLevel">The level of the ticket; the 2nd temple needs level 2.</param>
    /// <returns>A task.</returns>
    [TestCase(1)]
    [TestCase(3)]
    public async Task WithATicketOfAnotherLevelThePlayerIsRefusedAsync(int ticketLevel)
    {
        var (player, _) = await this.EnterWorldWithOpenTempleAsync().ConfigureAwait(false);
        var ticket = await this.AddTicketAsync(player, (byte)ticketLevel).ConfigureAwait(false);
        var before = Snapshot(player);

        await new EnterMiniGameAction().TryEnterMiniGameAsync(player, MiniGameType.IllusionTemple, TempleLevel, AnySlot).ConfigureAwait(false);

        AssertRefused(player, before, EnterResult.Failed);
        AssertToldTheTicketIsMissing(player);
        Assert.That(player.Inventory!.Items, Does.Contain(ticket), "the ticket stays");
        Assert.That(ticket.Durability, Is.EqualTo(1));
        Assert.That(EnterResult.Failed.ToIllusionTempleEnterResult(), Is.EqualTo(3), "shown as 'The admission and scroll levels do not match.'");
    }

    /// <summary>
    /// With a ticket of the right level while the entrance is open the player is admitted: warped into the temple's map,
    /// the ticket is used up and the fee paid.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithTheRightTicketInsideTheEntryWindowThePlayerIsAdmittedAsync()
    {
        var (player, _) = await this.EnterWorldWithOpenTempleAsync().ConfigureAwait(false);
        var ticket = await this.AddTicketAsync(player, TempleLevel).ConfigureAwait(false);
        var moneyBefore = player.Money;
        var fee = this._configuration.MiniGameDefinitions.Single(d => d.Type == MiniGameType.IllusionTemple && d.GameLevel == TempleLevel).EntranceFee;

        await new EnterMiniGameAction().TryEnterMiniGameAsync(player, MiniGameType.IllusionTemple, TempleLevel, AnySlot).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter!.CurrentMap?.Number, Is.EqualTo(TempleMapNumber), "warped into the 2nd temple");
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));
        Assert.That(player.CurrentMiniGame?.Definition.GameLevel, Is.EqualTo(TempleLevel));
        Assert.That(player.Inventory!.Items, Does.Not.Contain(ticket), "the ticket is used up");
        Assert.That(player.Money, Is.EqualTo(moneyBefore - fee), "the fee is paid");
        Mock.Get(player.ViewPlugIns.GetPlugIn<IMapChangePlugIn>()!).Verify(v => v.MapChangeAsync(), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMiniGameEnterResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(It.IsAny<MiniGameType>(), It.IsAny<EnterResult>()), Times.Never, "no refusal");

        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap?.Definition.Number, Is.EqualTo(TempleMapNumber));
    }

    /// <summary>The control: with the right ticket, but while the entrance is closed, the player is refused and keeps the ticket.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithTheRightTicketOutsideTheEntryWindowThePlayerIsRefusedAsync()
    {
        var (player, _) = await this.EnterWorldAsync(openTemple: false).ConfigureAwait(false);
        var ticket = await this.AddTicketAsync(player, TempleLevel).ConfigureAwait(false);
        var before = Snapshot(player);

        await new EnterMiniGameAction().TryEnterMiniGameAsync(player, MiniGameType.IllusionTemple, TempleLevel, AnySlot).ConfigureAwait(false);

        AssertRefused(player, before, EnterResult.NotOpen);
        Assert.That(player.Inventory!.Items, Does.Contain(ticket));
    }

    private static (short? Map, string Bag, long Money) Snapshot(Player player)
        => (player.SelectedCharacter!.CurrentMap?.Number, Bag(player), player.Money);

    private static string Bag(Player player)
        => string.Join(",", player.Inventory!.Items.OrderBy(i => i.ItemSlot).Select(i => $"{i.ItemSlot}:{i.Definition!.Group}:{i.Definition.Number}:{i.Level}:{i.Durability}"));

    private static void AssertRefused(Player player, (short? Map, string Bag, long Money) before, EnterResult result)
    {
        TestContext.Out.WriteLine("Messages: " + string.Join(" | ", Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Invocations.Select(i => i.Arguments[0])));
        TestContext.Out.WriteLine("Results: " + string.Join(" | ", Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMiniGameEnterResultPlugIn>()!).Invocations.Select(i => $"{i.Arguments[0]}/{i.Arguments[1]}")));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMiniGameEnterResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(MiniGameType.IllusionTemple, result), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IMapChangePlugIn>()!).Verify(v => v.MapChangeAsync(), Times.Never, "no map transfer");
        Assert.That(player.SelectedCharacter!.CurrentMap?.Number, Is.EqualTo(before.Map), "still on the map");
        Assert.That(player.CurrentMap?.Definition.Number, Is.EqualTo(before.Map));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(player.CurrentMiniGame, Is.Null);
        Assert.That(Bag(player), Is.EqualTo(before.Bag), "the bag is unchanged");
        Assert.That(player.Money, Is.EqualTo(before.Money), "no fee");
    }

    private static void AssertToldTheTicketIsMissing(Player player)
    {
        var expected = player.GetLocalizedMessage(nameof(PlayerMessage.MiniGameTicketRequired));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(expected, It.IsAny<MessageType>()), Times.Once);
    }

    private async Task<(Player Player, IllusionTempleStartPlugIn Start)> EnterWorldWithOpenTempleAsync()
        => await this.EnterWorldAsync(openTemple: true).ConfigureAwait(false);

    private async Task<(Player Player, IllusionTempleStartPlugIn Start)> EnterWorldAsync(bool openTemple)
    {
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], new NullLoggerFactory(), null, null);
        plugInManager.RegisterPlugIn<IPeriodicMiniGameStartPlugIn, IllusionTempleStartPlugIn>();
        var gameContext = new GameContext(this._configuration, this._contextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        var start = plugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.IllusionTemple) as IllusionTempleStartPlugIn
            ?? throw new InvalidOperationException("The Illusion Temple start plug-in isn't active.");
        start.Configuration = IllusionTempleStartConfiguration.Default;
        start.Configuration.Timetable.Clear(); // no scheduled start: the entrance opens only when forced, like /startit

        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync("test300").ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var character = player.Account!.Characters.OrderBy(c => c.CharacterSlot).First();

        // The same start for every test: in Lorencia's safe zone, with an empty bag (the in-memory account is shared by
        // the tests of this fixture, so the tickets of an earlier test are taken out).
        character.CurrentMap = this._configuration.Maps.Single(m => m.Number == 0);
        character.PositionX = 135;
        character.PositionY = 128;
        foreach (var item in character.Inventory!.Items.Where(i => i.ItemSlot >= InventoryConstants.FirstEquippableItemSlotIndex + InventoryConstants.EquippableSlotsCount).ToList())
        {
            character.Inventory.Items.Remove(item);
        }

        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.IsAlive, Is.True);
        Assert.That(player.SelectedCharacter!.CharacterStatus, Is.EqualTo(CharacterStatus.Normal), "an ordinary player, not a game master");
        Assert.That(player.Attributes![Stats.Level], Is.InRange(271, 320), "the level of the 2nd temple");
        Assert.That(player.SelectedCharacter.CharacterClass!.IsMasterClass, Is.False);
        player.Money = 10_000_000;

        var definition = this._configuration.MiniGameDefinitions.Single(d => d.Type == MiniGameType.IllusionTemple && d.GameLevel == TempleLevel);
        if (openTemple)
        {
            // What /startit does: the start is forced, and the next ticks of the periodic task open the entrances.
            start.ForceStart();
            for (var tick = 0; tick < 5 && await start.GetDurationUntilNextStartAsync(gameContext, definition).ConfigureAwait(false) != TimeSpan.Zero; tick++)
            {
                await start.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            }

            Assert.That(await start.GetDurationUntilNextStartAsync(gameContext, definition).ConfigureAwait(false), Is.EqualTo(TimeSpan.Zero), "the entrance is open");
        }
        else
        {
            Assert.That(await start.GetDurationUntilNextStartAsync(gameContext, definition).ConfigureAwait(false), Is.Not.EqualTo(TimeSpan.Zero), "the entrance is closed");
        }

        return (player, start);
    }

    private async Task<Item> AddTicketAsync(Player player, byte level)
    {
        var ticket = player.PersistenceContext.CreateNew<Item>();
        ticket.Definition = this._configuration.Items.Single(i => i is { Group: 13, Number: 51 }); // Scroll of Blood
        ticket.Level = level;
        ticket.Durability = 1;
        var slot = player.Inventory!.CheckInvSpace(ticket) ?? throw new InvalidOperationException("no free slot");
        Assert.That(await player.Inventory.AddItemAsync(slot, ticket).ConfigureAwait(false), Is.True);
        return ticket;
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
