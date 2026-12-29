// <copyright file="Batch9EventsSweepTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions.MiniGames;
using HNMO.GameLogic.Tests.Crywolf;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #9 mini-game entry guards, expired tickets, double-consume prevention, and Illusion Temple cleanup.</summary>
[TestFixture]
internal sealed class Batch9EventsSweepTests : MiniGameTestBase
{
    /// <summary>Entering a mini game is refused while BackupInventory is active, preserving ticket and money.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnterMiniGameRefusedWhileBackupInventoryActiveAsync()
    {
        this.SetLevel(50);
        var ticket = await this.AddTicketAsync(12, "13:18+1").ConfigureAwait(false);
        this.Money = 500_000;
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);

        await new EnterMiniGameAction().TryEnterMiniGameAsync(this.Player, MiniGameType.BloodCastle, 1, ticket.ItemSlot).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.CurrentMiniGame, Is.Null);
            Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(ticket));
            Assert.That(this.Player.Money, Is.EqualTo(500_000));
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo($"BloodCastle {EnterResult.Failed}"));
        });
        this.Player.BackupInventory = null;
    }

    /// <summary>Expired mini-game tickets are skipped; an expired ticket alone is refused, and a valid later ticket is used.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnterMiniGameSkipsExpiredTicketsAsync()
    {
        this.SetLevel(50);
        var expired = await this.AddTicketAsync(12, "13:18+1").ConfigureAwait(false);
        expired.ExpiresAtUtc = this.World.Clock.UtcNow.AddMinutes(-1);
        this.Money = 500_000;

        await new EnterMiniGameAction().TryEnterMiniGameAsync(this.Player, MiniGameType.BloodCastle, 1, 12).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.CurrentMiniGame, Is.Null);
            Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(expired));
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo($"BloodCastle {EnterResult.Failed}"));
        });

        var valid = await this.AddTicketAsync(13, "13:18+1").ConfigureAwait(false);
        valid.ExpiresAtUtc = this.World.Clock.UtcNow.AddMinutes(30);
        await new EnterMiniGameAction().TryEnterMiniGameAsync(this.Player, MiniGameType.BloodCastle, 1, 12).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.CurrentMiniGame, Is.Not.Null);
            Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(expired));
            Assert.That(this.Player.Inventory.GetItem(13), Is.Null);
        });
    }

    /// <summary>Imperial Guardian skips expired tickets, refuses when BackupInventory is active, and does not double-consume when TicketItem is set.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ImperialGuardianGuardsBackupExpiredAndDoubleConsumeAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ImperialGuardianFeaturePlugIn>();
        var plugIn = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<ImperialGuardianFeaturePlugIn>()!;
        plugIn.Configuration = new() { IsPartyRequired = false, FixedDay = 1 };

        var def = (Model.MiniGameDefinition)this.Get(MiniGameType.ImperialGuardian, 1);
        def.IsActive = true;
        var ticketKind = this.Kind("14:102");
        def.TicketItem = ticketKind;
        def.TicketItemLevel = 0;
        def.MinimumCharacterLevel = 1;
        def.MaximumCharacterLevel = 400;

        this.SetLevel(200);
        await this.TalkAsync(NpcWindow.JerintGaionEvententry).ConfigureAwait(false);

        // Expired ticket skipped -> MissingTicket.
        var expired = await this.AddTicketAsync(12, "14:102+0", durability: 2).ConfigureAwait(false);
        expired.ExpiresAtUtc = this.World.Clock.UtcNow.AddSeconds(-10);
        await new EnterImperialGuardianAction().TryEnterAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.CurrentMiniGame, Is.Null);
            Assert.That(expired.Durability, Is.EqualTo(2));
        });

        // BackupInventory blocks entry.
        var valid = await this.AddTicketAsync(13, "14:102+0", durability: 3).ConfigureAwait(false);
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        await new EnterImperialGuardianAction().TryEnterAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.CurrentMiniGame, Is.Null);
            Assert.That(valid.Durability, Is.EqualTo(3));
        });
        this.Player.BackupInventory = null;

        // With definition.TicketItem set, entering consumes exactly 1 use (not 2).
        await new EnterImperialGuardianAction().TryEnterAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.CurrentMiniGame, Is.Not.Null);
            Assert.That(valid.Durability, Is.EqualTo(2));
        });
    }

    /// <summary>Removing a player from Illusion Temple cleans up tracked skill effects for that player.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IllusionTempleRemovesTrackedEffectsOnPlayerRemovedAsync()
    {
        var def = this.Get(MiniGameType.IllusionTemple, 1);
        await using var gameContext = new GameContext(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, this.World.Realm, this.World.Clock);
        await using var game = new IllusionTempleGame(def, gameContext);
        var effectsField = typeof(IllusionTempleGame).GetField("_effects", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var teamsField = typeof(IllusionTempleGame).GetField("_teams", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var effects = (Dictionary<(Player Player, short Skill), MagicEffect>)effectsField.GetValue(game)!;
        var teams = (Dictionary<Player, IllusionTempleTeam>)teamsField.GetValue(game)!;

        teams[this.Player] = IllusionTempleTeam.AlliedForces;
        effects[(this.Player, 210)] = new MagicEffect(new() { Number = 210 }, TimeSpan.FromSeconds(15), []);
        Assert.That(effects, Has.Count.EqualTo(1));

        var onRemoved = typeof(IllusionTempleGame).GetMethod("OnPlayerRemoved", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        onRemoved.Invoke(game, [this.Player]);

        Assert.Multiple(() =>
        {
            Assert.That(effects, Is.Empty);
            Assert.That(teams, Is.Empty);
        });
    }
}

/// <summary>Regression tests for Batch #9 Crywolf altar disconnect release.</summary>
[TestFixture]
internal sealed class Batch9CrywolfDisconnectTests : CrywolfTestBase
{
    /// <summary>A contracted Crywolf altar is released when its contractor disconnects while still alive on the altar coordinates.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AltarReleasesContractWhenContractorDisconnectsAsync()
    {
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        elf.Position = new(AltarColumn, 100);
        Assert.That(await this.TryAsync(elf).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(this.Event.ContractedAltarCount, Is.EqualTo(1));

        Assert.That(await elf.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false), Is.True);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.ContractedAltarCount, Is.Zero);
    }
}
