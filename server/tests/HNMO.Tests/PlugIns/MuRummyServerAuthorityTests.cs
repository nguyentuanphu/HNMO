// <copyright file="MuRummyServerAuthorityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.S6Events;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Views;
using HNMO.Persistence.BasicModel;
using Moq;
using NUnit.Framework;

/// <summary>
/// Server-authoritative MU Rummy packet (<c>F5 6C</c> -> <c>F5 6D</c>) tests (T2).
/// </summary>
[TestFixture]
public class MuRummyServerAuthorityTests
{
    private string _statePath = string.Empty;

    /// <summary>Sets up an isolated temp state file for <see cref="S6EventsPlugIn"/>.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-rummy-t2-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes the temp state file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>
    /// Verifies <c>HandleRummyPacketAsync</c> enforces server-authoritative combine, start, hand revision,
    /// meld validation, duplicate/out-of-range slot rejection, finish, and disabled-event negative controls.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async ValueTask RummyPacketLifecycleEnforcesServerAuthorityAndRevisionAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LoginName = "rummy_t2";
        player.SelectedCharacter!.Name = "rummy_t2";
        var ctx = player.PersistenceContext;
        var cfg = player.GameContext.Configuration;
        cfg.MaximumInventoryMoney = int.MaxValue;
        var pieceDef = new ItemDefinition { Group = 14, Number = 215, Width = 1, Height = 1, Durability = 24, Name = "Card Piece" };
        var deckDef = new ItemDefinition { Group = 14, Number = 216, Width = 1, Height = 1, Durability = 1, Name = "Card Deck" };
        cfg.Items.Add(pieceDef);
        cfg.Items.Add(deckDef);

        player.GameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        player.GameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
        var plugIn = S6EventsPlugIn.Get(player.GameContext)!;
        plugIn.IsSeasonNineRealm = () => true;

        // Negative control: disabled event rejects all actions.
        plugIn.Configuration = new S6EventsConfiguration { Enabled = true, MuRummyEnabled = false, FileName = this._statePath };
        await plugIn.HandleRummyPacketAsync(player, """{"action":"start"}""").ConfigureAwait(false);
        var disabledDoc = LastState(player);
        Assert.That(disabledDoc.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(disabledDoc.GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(disabledDoc.GetProperty("error").GetString(), Is.EqualTo("disabled"));

        plugIn.Configuration = new S6EventsConfiguration { Enabled = true, MuRummyEnabled = true, FileName = this._statePath };

        // Negative control: combine with insufficient pieces.
        await plugIn.HandleRummyPacketAsync(player, """{"action":"combine"}""").ConfigureAwait(false);
        var noPiecesDoc = LastState(player);
        Assert.That(noPiecesDoc.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(noPiecesDoc.GetProperty("error").GetString(), Is.EqualTo("insufficient_pieces"));

        // Add 24 card pieces and combine -> 1 deck.
        var stack = ctx.CreateNew<Item>();
        stack.Definition = pieceDef;
        stack.Durability = 24;
        await player.Inventory!.AddItemAsync(12, stack).ConfigureAwait(false);

        await plugIn.HandleRummyPacketAsync(player, """{"action":"combine"}""").ConfigureAwait(false);
        var combineDoc = LastState(player);
        Assert.That(combineDoc.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(combineDoc.GetProperty("pieces").GetInt32(), Is.EqualTo(0));
        Assert.That(combineDoc.GetProperty("decks").GetInt32(), Is.EqualTo(1));

        // Start game -> structured 5-card hand, rev 1, deckLeft 19.
        await plugIn.HandleRummyPacketAsync(player, """{"action":"start"}""").ConfigureAwait(false);
        var startDoc = LastState(player);
        Assert.That(startDoc.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(startDoc.GetProperty("active").GetBoolean(), Is.True);
        Assert.That(startDoc.GetProperty("rev").GetInt32(), Is.EqualTo(1));
        Assert.That(startDoc.GetProperty("deckLeft").GetInt32(), Is.EqualTo(19));
        Assert.That(startDoc.GetProperty("hand").GetArrayLength(), Is.EqualTo(5));

        // Negative control: stale revision is rejected.
        await plugIn.HandleRummyPacketAsync(player, """{"action":"match","rev":999,"slots":[1,2,3]}""").ConfigureAwait(false);
        var staleDoc = LastState(player);
        Assert.That(staleDoc.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(staleDoc.GetProperty("error").GetString(), Is.EqualTo("stale_revision"));

        // Negative control: duplicate slot index is rejected.
        await plugIn.HandleRummyPacketAsync(player, """{"action":"match","rev":1,"slots":[1,1,2]}""").ConfigureAwait(false);
        var dupDoc = LastState(player);
        Assert.That(dupDoc.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(dupDoc.GetProperty("error").GetString(), Is.EqualTo("invalid_slots"));

        // Negative control: out-of-range slot index is rejected.
        await plugIn.HandleRummyPacketAsync(player, """{"action":"match","rev":1,"slots":[1,2,9]}""").ConfigureAwait(false);
        var oobDoc = LastState(player);
        Assert.That(oobDoc.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(oobDoc.GetProperty("error").GetString(), Is.EqualTo("invalid_slots"));

        // Finish game -> delivers reward once; second finish is rejected.
        await plugIn.HandleRummyPacketAsync(player, """{"action":"finish"}""").ConfigureAwait(false);
        var finishDoc = LastState(player);
        Assert.That(finishDoc.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(finishDoc.GetProperty("active").GetBoolean(), Is.False);
        Assert.That(player.Money, Is.EqualTo(500_000));

        await plugIn.HandleRummyPacketAsync(player, """{"action":"finish"}""").ConfigureAwait(false);
        var secondFinishDoc = LastState(player);
        Assert.That(secondFinishDoc.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(secondFinishDoc.GetProperty("error").GetString(), Is.EqualTo("no_game"));
        Assert.That(player.Money, Is.EqualTo(500_000));
    }

    private static JsonElement LastState(Player player)
    {
        var json = (string)Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!).Invocations
            .Last(i => i.Method.Name == nameof(IHnmoS9ServerFeaturesViewPlugIn.ShowMuRummyStateAsync)).Arguments[0];
        return JsonDocument.Parse(json).RootElement.Clone();
    }
}
