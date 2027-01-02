// <copyright file="MuRummySeasonNineOnlyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.PlugIns;
using Moq;

/// <summary>
/// Verifies that Mu Rummy drops, <c>/rummy</c> commands, and <c>HnmoMuRummyCommand</c> packets
/// are blocked outside Season 9 (Season 6.3, Arena, Classic) even when <see cref="S6EventsPlugIn"/>
/// and <see cref="S6EventsConfiguration.MuRummyEnabled"/> are active.
/// </summary>
[TestFixture]
public class MuRummySeasonNineOnlyTests
{
    private string _stateFile = null!;

    /// <summary>Allocates a temporary S6 events state file.</summary>
    [SetUp]
    public void SetUp() => this._stateFile = Path.Combine(Path.GetTempPath(), $"hnmo_rummy_{Guid.NewGuid():N}.json");

    /// <summary>Cleans up the temporary S6 events state file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._stateFile))
        {
            File.Delete(this._stateFile);
        }
    }

    /// <summary>
    /// Verifies Card Piece drops, <c>/rummy</c>, and Rummy packets are disabled on non-Season 9 realms
    /// and work on Season 9 realms.
    /// </summary>
    [Test]
    public async Task MuRummyRunsOnlyInSeasonNineAsync()
    {
        var plugin = new S6EventsPlugIn
        {
            Configuration = new S6EventsConfiguration
            {
                Enabled = true,
                MuRummyEnabled = true,
                MuRummyCardPieceDropRatePer10k = 10_000,
                FileName = this._stateFile,
            },
            IsSeasonNineRealm = () => false,
        };

        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration
            {
                TypeId = typeof(S6EventsPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(plugin.Configuration),
            },
        ]);

        using var persistence = gameContext.PersistenceContextProvider.CreateNewContext();
        var cardPieceDef = persistence.CreateNew<ItemDefinition>();
        cardPieceDef.Group = 14;
        cardPieceDef.Number = 215;
        cardPieceDef.Name = "Card Piece";
        cardPieceDef.Durability = 24;
        gameContext.Configuration.Items.Add(cardPieceDef);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns(0);
        var monster = new MonsterDefinition { Number = 1 };

        // Non-Season 9: no drop, no /rummy command, no packet action.
        Assert.That(plugin.RollExtraDrop(gameContext, monster, randomizer.Object), Is.Null);
        Assert.That(await plugin.HandleRummyCommandAsync(player, "/rummy status").ConfigureAwait(false), Is.False);
        Assert.That(await plugin.HandleRummyPacketAsync(player, """{"action":"status"}""").ConfigureAwait(false), Is.False);

        // Season 9: drops Card Piece (14-215).
        plugin.IsSeasonNineRealm = () => true;
        var dropped = plugin.RollExtraDrop(gameContext, monster, randomizer.Object);
        Assert.That(dropped, Is.Not.Null);
        Assert.That(dropped!.Definition, Is.SameAs(cardPieceDef));

        // A card piece which is switched off doesn't drop.
        cardPieceDef.IsActive = false;
        Assert.That(plugin.RollExtraDrop(gameContext, monster, randomizer.Object), Is.Null);
        cardPieceDef.IsActive = true;

        // Command list excludes /rummy outside Season 9 and includes it in Season 9.
        gameContext.PlugInManager.RegisterPlugIn<HNMO.GameLogic.PlugIns.ChatCommands.IChatCommandPlugIn, RummyChatCommandPlugIn>();
        var previousRealmCheck = HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandTypeExtensions.IsSeasonNineRealm;
        try
        {
            HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandTypeExtensions.IsSeasonNineRealm = () => false;
            Assert.That(
                HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandTypeExtensions.GetAvailableChatCommands(player).Select(c => c.Command),
                Does.Not.Contain("/rummy"));

            HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandTypeExtensions.IsSeasonNineRealm = () => true;
            Assert.That(
                HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandTypeExtensions.GetAvailableChatCommands(player).Select(c => c.Command),
                Does.Contain("/rummy"));
        }
        finally
        {
            HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandTypeExtensions.IsSeasonNineRealm = previousRealmCheck;
        }
    }
}
