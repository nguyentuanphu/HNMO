// <copyright file="EnterDoppelgangerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests for the entrance of the Doppelganger event.</summary>
[TestFixture]
internal class EnterDoppelgangerTests : MiniGameTestBase
{
    private const MiniGameType Type = MiniGameType.Doppelganger;

    /// <summary>Makes four maps, and switches the event on.</summary>
    [SetUp]
    public void SetUpMaps()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, DoppelgangerFeaturePlugIn>();
        var first = (Persistence.BasicModel.MiniGameDefinition)this.Get(Type, 1);
        
        // The stored definitions name no ticket.
        (first.TicketItem, first.FreeTicketItem, first.MaximumPlayerCount) = (null, null, 5);
        for (byte level = 2; level < 5; level++)
        {
            this.World.Configuration.MiniGameDefinitions.Add(new Persistence.BasicModel.MiniGameDefinition
            {
                Id = Guid.NewGuid(), Type = Type, GameLevel = level, MapCreationPolicy = first.MapCreationPolicy, MaximumPlayerCount = 5, AllowParty = true, Entrance = first.Entrance,
                MinimumCharacterLevel = 1, MaximumCharacterLevel = 400, MinimumSpecialCharacterLevel = 1, MaximumSpecialCharacterLevel = 400,
            });
        }

        this.SetLevel(250);
    }

    /// <summary>ELT-25: the map comes by chance, and a mirror is taken before a free ticket. The dialog is closed.</summary>
    [Test]
    public async Task MirrorFirstAsync()
    {
        await this.AddTicketAsync(12, "13:125+0", 3).ConfigureAwait(false);
        await this.AddTicketAsync(20, "14:111+0").ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.LugardDoppelgangerEntry).ConfigureAwait(false);
        Assert.That(await this.EnterAsync(0xFF, 2).ConfigureAwait(false), Does.EndWith("Doppelganger Success"));
        Assert.That((this.Player.CurrentMiniGame!.Definition.GameLevel, this.Player.OpenedNpc), Is.EqualTo(((byte)3, (GameLogic.NPC.NonPlayerCharacter?)null)));
        Assert.That((this.Player.Inventory!.GetItem(20), this.Player.Inventory.GetItem(12)!.Durability), Is.EqualTo(((DataModel.Entities.Item?)null, 3d)));
    }

    /// <summary>The slot which the player names decides, whatever the kind and level of the ticket.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="used">The slot of the ticket which is used.</param>
    [TestCase(12, 12)]
    [TestCase(20, 20)]
    [TestCase(21, 21)]
    [TestCase(22, 20)]
    [TestCase(255, 20)]
    public async Task NamedTicketAsync(byte slot, int used)
    {
        await this.AddTicketAsync(12, "13:125+0", 3).ConfigureAwait(false);
        await this.AddTicketAsync(20, "14:111+0", 3).ConfigureAwait(false);
        await this.AddTicketAsync(21, "14:111+4", 3).ConfigureAwait(false);
        Assert.That(await this.EnterAsync(slot).ConfigureAwait(false), Does.EndWith("Doppelganger Success"));
        Assert.That(this.Player.Inventory!.Items.Single(x => x.Durability < 3), Has.Property("ItemSlot").EqualTo(used).And.Property("Durability").EqualTo(2));
    }

    /// <summary>A used up ticket doesn't count, also if it's named.</summary>
    [Test]
    public async Task UsedUpTicketAsync()
    {
        await this.AddTicketAsync(12, "14:111+0", 0).ConfigureAwait(false);
        Assert.That(await this.EnterAsync(12).ConfigureAwait(false), Is.EqualTo("Doppelganger Failed"));
        await this.AddTicketAsync(20, "13:125+0", 2).ConfigureAwait(false);
        Assert.That(await this.EnterAsync(12).ConfigureAwait(false), Does.EndWith("Doppelganger Success"));
        Assert.That(this.Player.Inventory!.GetItem(20)!.Durability, Is.EqualTo(1));
    }

    /// <summary>Without a ticket nobody comes in.</summary>
    [Test]
    public async Task WithoutTicketAsync()
        => Assert.That((await this.EnterAsync(0xFF).ConfigureAwait(false), this.Player.CurrentMiniGame), Is.EqualTo(("Doppelganger Failed", (MiniGameContext?)null)));

    /// <summary>A game which is already open is taken, unless it's full.</summary>
    /// <param name="state">Its state.</param>
    /// <param name="maximum">The number of players which it can have.</param>
    /// <param name="level">The level of the game which is entered.</param>
    [TestCase(MiniGameState.Open, 5, 4)]
    [TestCase(MiniGameState.Open, 0, 1)]
    [TestCase(MiniGameState.Playing, 5, 1)]
    public async Task RunningGameAsync(MiniGameState state, int maximum, int level)
    {
        this.Get(Type, 4).MaximumPlayerCount = maximum;
        this.Run(Type, 4).Set(state);
        await this.AddTicketAsync(12, "14:111+0").ConfigureAwait(false);
        Assert.That(await this.EnterAsync(0xFF).ConfigureAwait(false), Does.EndWith("Doppelganger Success"));
        Assert.That(this.Player.CurrentMiniGame!.Definition.GameLevel, Is.EqualTo(level));
    }

    /// <summary>ELT-26: it isn't there in every realm. The ticket stays then. The feature only has the settings.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="isOn">Whether the feature is on.</param>
    /// <param name="isIn">Whether the player enters.</param>
    [TestCase(RealmKind.SeasonSix, true, true)]
    [TestCase(RealmKind.SeasonNine, true, true)]
    [TestCase(RealmKind.Classic, true, false)]
    [TestCase(RealmKind.SeasonSix, false, true)]
    public async Task DisabledAsync(RealmKind realm, bool isOn, bool isIn)
    {
        await this.AddTicketAsync(12, "14:111+0").ConfigureAwait(false);
        this.World.Realm = realm;
        if (!isOn)
        {
            this.World.PlugInManager.DeactivatePlugIn<DoppelgangerFeaturePlugIn>();
        }

        Assert.That(await this.EnterAsync(0xFF).ConfigureAwait(false), Does.EndWith(isIn ? "Doppelganger Success" : "Doppelganger Failed"));
        Assert.That(this.Player.Inventory!.GetItem(12) is null, Is.EqualTo(isIn));
    }

    private async Task<string> EnterAsync(byte slot, int map = 0)
    {
        this.Views.TakeLog();
        await new EnterDoppelgangerAction(new FixedRandom(map)).TryEnterAsync(this.Player, slot).ConfigureAwait(false);
        return string.Join(", ", this.Views.TakeLog());
    }

    private sealed class FixedRandom(int value) : RandomSourceBase
    {
        public override int NextInt(int min, int max) => value;

        public override double NextDouble() => throw new NotSupportedException();
    }
}
