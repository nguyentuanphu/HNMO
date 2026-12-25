// <copyright file="ResetCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Resets;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.ChatCommands;
using HNMO.GameLogic.Views.Login;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the commands about resets.</summary>
[TestFixture]
internal sealed class ResetCommandTests : ChatCommandTestBase
{
    private readonly ResetFeaturePlugIn _reset = new();
    private readonly StatResetFeaturePlugIn _stats = new();
    private Model.AttributeDefinition _strength = null!;
    private Model.AttributeDefinition _energy = null!;
    private Model.ItemDefinition _jewel = null!;

    /// <summary>A reset takes money, and gives a new level, new stats and points. Then the character is at home.</summary>
    /// <param name="isKeeping">Whether stats and free points stay, and the character, too.</param>
    /// <param name="expected">The state after it.</param>
    /// <param name="log">What the client is told.</param>
    /// <returns>The task.</returns>
    [TestCase(false, "level 10, 14580 exp, 3 resets, 150 points, 10 str, 20 ene, 200 zen", "money 200|stats|level 10")]
    [TestCase(true, "level 10, 14580 exp, 3 resets, 180 points, 200 str, 100 ene, 200 zen", "money 200|level 10")]
    public async Task ResetAsync(bool isKeeping, string expected, string log)
    {
        this.UseSettings(new() { RequiredLevel = 400, RequiredMoney = 100, ResetStats = !isKeeping, ReplacePointsPerReset = !isKeeping, MoveHome = !isKeeping, LogOut = false });
        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Does.StartWith(log));
        Assert.That(Describe(this.Bob), Is.EqualTo(expected));
        if (!isKeeping)
        {
            await this.Bob.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        Assert.That(this.Bob.CurrentMap, Is.SameAs(isKeeping ? this.World.FirstMap : this.World.SecondMap));
        Assert.That((this.Bob.Position.X, this.Bob.Position.Y), Is.EqualTo(isKeeping ? (100, 100) : (7, 8)));
        Assert.That(Describe(this.Admin), Is.EqualTo("level 400, 5 exp, 2 resets, 30 points, 200 str, 100 ene, 500 zen"));
        Assert.That(this.Bob.Attributes![Stats.CurrentHealth], Is.EqualTo(50), "A reset doesn't heal.");
    }

    /// <summary>Whatever is missing, nothing changes.</summary>
    /// <param name="level">The needed level.</param>
    /// <param name="limit">The highest number of resets.</param>
    /// <param name="money">The price.</param>
    /// <param name="hasItem">Whether there is the needed item, but only one; <c>null</c> if none is needed.</param>
    /// <param name="expected">What the player is told.</param>
    /// <returns>The task.</returns>
    [TestCase(401, 2, 200, false, "You need level 401 for a reset.")]
    [TestCase(400, 2, 200, false, "You have reached the highest number of resets: 2")]
    [TestCase(400, 3, 167, null, "You need 501 Zen for a reset.")]
    [TestCase(400, 0, 167, false, "You need 2 x Jewel for a reset.")]
    [TestCase(400, null, 167, false, "You need 2 x Jewel for a reset.")]
    [TestCase(400, 0, 166, true, "You need 2 x Jewel for a reset.")]
    public async Task RefusalAsync(int level, int? limit, int money, bool? hasItem, string expected)
    {
        this.UseSettings(new() { RequiredLevel = level, ResetLimit = limit, RequiredMoney = money, RequiredResetItem = this._jewel, ItemCostTiers = [new() { RequiredItemAmount = hasItem is null ? 0 : 2 }] });
        if (hasItem is true)
        {
            await this.GiveAsync(12, 1).ConfigureAwait(false);
        }

        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Is.EqualTo($"BlueNormal: {expected}"));
        Assert.That(Describe(this.Bob), Is.EqualTo("level 400, 5 exp, 2 resets, 30 points, 200 str, 100 ene, 500 zen"));
        Assert.That(this.Bob.Inventory!.Items.Count(), Is.EqualTo(hasItem is true ? 1 : 0));
    }

    /// <summary>An open window, a store or a death prevents it.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <returns>The task.</returns>
    [TestCase("npc")]
    [TestCase("store")]
    [TestCase("dead")]
    public async Task BusyAsync(string reason)
    {
        this.UseSettings(new() { RequiredMoney = 0 });
        this._stats.Configuration = new() { RequiredMoney = 0 };
        switch (reason)
        {
            case "npc":
                await this.Bob.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
                break;
            case "store":
                this.Bob.ShopStorage!.StoreOpen = true;
                break;
            default:
                await this.Bob.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
        }

        Log(this.Bob);
        await new ResetCharacterAction().ResetCharacterAsync(this.Bob).ConfigureAwait(false);
        await new ResetStatsAction().ResetStatsAsync(this.Bob).ConfigureAwait(false);
        Assert.That(Log(this.Bob), Is.EqualTo("BlueNormal: Close all windows before you reset.|BlueNormal: Close all windows before you reset your stats."));
        Assert.That(this.Bob.Attributes![Stats.Resets], Is.EqualTo(2));
    }

    /// <summary>Items in the bag are used up piece by piece, but not what the character wears. A locked one stops everything.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemsAsync()
    {
        var restrictions = new TestRestrictions();
        this.World.Restrictions = restrictions;
        this.UseSettings(new() { RequiredMoney = 1, MoveHome = false, LogOut = false, RequiredResetItem = this._jewel, ItemCostTiers = [new() { RequiredItemAmount = 4 }] });
        var worn = await this.GiveAsync(10, 1).ConfigureAwait(false);
        await this.GiveAsync(12, 1).ConfigureAwait(false);
        var stack = await this.GiveAsync(13, 5).ConfigureAwait(false);
        restrictions.Locked.Add(RestrictedAction.Sell);
        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Is.EqualTo("BlueNormal: locked"));
        Assert.That((this.Bob.Money, this.Bob.Inventory!.Items.Count()), Is.EqualTo((500, 3)));
        restrictions.Locked.Clear();
        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Is.EqualTo("money 497|removed 12|durability 2|stats|level 10"));
        Assert.That(this.Bob.Inventory.Items, Is.EquivalentTo(new[] { worn, stack }));
        Assert.That((stack.Durability, worn.Durability), Is.EqualTo((2d, 1d)));
    }

    /// <summary>The settings can send the player back to its characters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LogOutAsync()
    {
        this.UseSettings(new() { RequiredMoney = 0, ReplacePointsPerReset = false, LevelAfterReset = 1000 });
        this.Bob.SelectedCharacter!.LevelUpPoints = int.MaxValue - 1;
        var character = this.Bob.SelectedCharacter!;
        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Does.EndWith("logout BackToCharacterSelection"));
        Assert.That((this.Bob.SelectedCharacter, character.LevelUpPoints), Is.EqualTo(((Character?)null, int.MaxValue)));
        Assert.That(character.CurrentMap, Is.SameAs(this.World.SecondMap.Definition));
        Assert.That(character.Attributes.Single(x => x.Definition == Stats.Level).Value, Is.EqualTo(400f));
    }

    /// <summary>The resets of HNMO go before.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnRulesAsync()
    {
        this.UseSettings(new() { RequiredMoney = 0 });
        var rules = new OwnRules();
        this.World.ResetRules = rules;
        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Is.Empty);
        Assert.That((rules.Players.Single(), this.Bob.Attributes![Stats.Resets]), Is.EqualTo((this.Bob, 2f)));
    }

    /// <summary>What the player is told before a reset.</summary>
    /// <param name="limit">The highest number of resets.</param>
    /// <param name="hasItem">Whether an item is needed.</param>
    /// <param name="expected">What the player is told.</param>
    /// <returns>The task.</returns>
    [TestCase(0, false, "Reset 3: level 400, 300 Zen. Points: 150, altogether 300.")]
    [TestCase(3, true, "Reset 3: level 400, 300 Zen, 1 x Jewel. Points: 150, altogether 300.")]
    [TestCase(2, false, "You have reached the highest number of resets: 2")]
    public async Task InfoAsync(int limit, bool hasItem, string expected)
    {
        this.UseSettings(new() { ResetLimit = limit, RequiredMoney = 100, PointsPerReset = 0, RequiredResetItem = hasItem ? this._jewel : null, ItemCostTiers = [new() { RequiredItemAmount = 1 }] });
        Assert.That(await this.WriteAsync(this.Bob, "/resetinfo").ConfigureAwait(false), Is.EqualTo($"BlueNormal: {expected}"));
    }

    /// <summary>Somebody who is only logged in is told so.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InfoWithoutCharacterAsync()
    {
        this.UseSettings(new());
        var (guest, _) = await this.World.LogInAsync().ConfigureAwait(false);
        await using var leaving = guest.ConfigureAwait(false);
        await new ResetInfoChatCommandPlugIn().HandleCommandAsync(guest, "/resetinfo").ConfigureAwait(false);
        Assert.That(Log(guest), Is.EqualTo("BlueNormal: You haven't entered the game yet."));
    }

    /// <summary>A game master sees and changes the number.</summary>
    /// <param name="limit">The highest number of resets.</param>
    /// <param name="message">The message.</param>
    /// <param name="expected">The answer.</param>
    /// <param name="resets">The resets of the player after it.</param>
    /// <returns>The task.</returns>
    [TestCase(0, "/getresets Bob", "Resets of Bob: 2", 2)]
    [TestCase(0, "/getresets", "Resets of Admin: 2", 2)]
    [TestCase(null, "/setresets 9 Bob", "The number of resets is now 9.", 9)]
    [TestCase(1, "/setresets 1 Bob", "The number of resets is now 1.", 1)]
    [TestCase(1, "/setresets 3 Bob", "The number of resets must be between 0 and 1.", 2)]
    [TestCase(0, "/setresets 9 Bob", "The number of resets is now 9.", 9)]
    [TestCase(9, "/setresets 9 Bob", "The number of resets is now 9.", 9)]
    [TestCase(9, "/setresets 0 Bob", "The number of resets is now 0.", 0)]
    [TestCase(9, "/setresets 10 Bob", "The number of resets must be between 0 and 9.", 2)]
    [TestCase(9, "/setresets -1 Bob", "The number of resets must be between 0 and 9.", 2)]
    [TestCase(0, "/setresets -1 Bob", "The number of resets must be 0 or higher.", 2)]
    public async Task GameMasterAsync(int? limit, string message, string expected, int resets)
    {
        this.UseSettings(new() { ResetLimit = limit });
        Assert.That(await this.WriteAsync(this.Admin, message).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {expected}"));
        Assert.That((this.Bob.Attributes![Stats.Resets], this.Bob.SelectedCharacter!.Attributes.Single(x => x.Definition == Stats.Resets).Value), Is.EqualTo(((float)resets, (float)resets)));
        Assert.That(Log(this.Bob), Is.EqualTo(message[1] == 's' && resets != 2 ? "stats" : string.Empty));
    }

    /// <summary>The first reset of a character which has no number yet is stored as well.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FirstResetAsync()
    {
        this.UseSettings(new() { RequiredMoney = 0, MoveHome = false, LogOut = false });
        await this.Bob.DisposeAsync().ConfigureAwait(false);
        var character = this.World.Character();
        this.Prepare(character);
        character.Attributes.Remove(character.Attributes.Single(x => x.Definition == Stats.Resets));
        var (player, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        await using var leaving = player.ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        await this.WriteAsync(player, "/reset").ConfigureAwait(false);
        Assert.That((player.Attributes[Stats.Resets], character.Attributes.Single(x => x.Definition == Stats.Resets).Value), Is.EqualTo((1f, 1f)));
    }

    /// <summary>Everything is stored at once. Stats which weren't raised give no points, and without a price nobody needs money.</summary>
    /// <param name="message">The command.</param>
    /// <param name="expected">The state after it.</param>
    /// <returns>The task.</returns>
    [TestCase("/reset", "level 10, 14580 exp, 3 resets, 150 points, 10 str, 20 ene, 0 zen")]
    [TestCase("/resetstats", "level 400, 5 exp, 2 resets, 110 points, 10 str, 20 ene, 0 zen")]
    public async Task StoredAsync(string message, string expected)
    {
        this.UseSettings(new() { RequiredMoney = 0, MoveHome = false, LogOut = false });
        this._stats.Configuration = new() { RequiredMoney = 0, MoveHome = false, LogOut = false };
        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this.World.PersistenceContextProvider);
        this.World.PersistenceContextProvider = proxy;
        await this.Bob.DisposeAsync().ConfigureAwait(false);
        var character = this.World.Character(5, 100);
        this.Prepare(character);
        character.Inventory!.Money = 0;
        character.Attributes.Single(x => x.Definition == Stats.BaseStrength).Value = 10;
        var (player, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        await using var leaving = player.ConfigureAwait(false);
        provider.Log.Clear();
        await this.WriteAsync(player, message).ConfigureAwait(false);
        Assert.That(Describe(player), Is.EqualTo(expected));
        Assert.That(provider.Log.Count(x => x == nameof(IContext.SaveChangesAsync)), Is.EqualTo(1));
    }

    /// <summary>Without the feature or its settings, the player is told so.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwitchedOffAsync()
    {
        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Is.EqualTo("BlueNormal: Resets are switched off on this server."));
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Is.EqualTo("BlueNormal: Resetting stats is switched off on this server."));
        await this.CheckInactiveAsync().ConfigureAwait(false);
        this.UseSettings(null);
        Assert.That(await this.WriteAsync(this.Bob, "/reset").ConfigureAwait(false), Is.EqualTo("BlueNormal: Resets aren't set up on this server."));
        await this.CheckInactiveAsync().ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Is.EqualTo("BlueNormal: Resetting stats isn't set up on this server."));
        this._stats.Configuration = new() { ChatCommandEnabled = false };
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Is.EqualTo("BlueNormal: The command for resetting stats is switched off."));
    }

    /// <summary>All spent points come back, for money and an item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StatsAsync()
    {
        this.UseSettings(null);
        this._stats.Configuration = new() { RequiredLevel = 401, RequiredMoney = 501, RequiredResetItem = this._jewel, MoveHome = false, LogOut = false };
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Is.EqualTo("BlueNormal: You can only reset your stats in a safe zone."));
        this.Bob.Position = new(5, 100);
        var worn = await this.GiveAsync(10, 1).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Is.EqualTo("BlueNormal: You need level 401 to reset your stats."));
        this._stats.Configuration.RequiredLevel = 400;
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Is.EqualTo("BlueNormal: You need 501 Zen to reset your stats."));
        this._stats.Configuration.RequiredMoney = 500;
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Is.EqualTo("BlueNormal: You need 1 x Jewel to reset your stats."));
        await this.GiveAsync(12, 2).ConfigureAwait(false);
        Assert.That(Describe(this.Bob), Is.EqualTo("level 400, 5 exp, 2 resets, 30 points, 200 str, 100 ene, 500 zen"));
        Assert.That(
            await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false),
            Is.EqualTo("money 0|durability 1|BlueNormal: Your stats have been reset. You have 300 free points now.|stats"));
        Assert.That(Describe(this.Bob), Is.EqualTo("level 400, 5 exp, 2 resets, 300 points, 10 str, 20 ene, 0 zen"));
        Assert.That(this.Bob.Inventory!.EquippedItems, Is.EqualTo(new[] { worn }));
    }

    /// <summary>At the end the character is at home, and the player is back at its characters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StatsAndHomeAsync()
    {
        this.UseSettings(null);
        this._stats.Configuration = new() { RequiredMoney = 0 };
        this.Bob.Position = new(5, 100);
        var character = this.Bob.SelectedCharacter!;
        Assert.That(await this.WriteAsync(this.Bob, "/resetstats").ConfigureAwait(false), Does.EndWith("logout BackToCharacterSelection"));
        Assert.That((this.Bob.SelectedCharacter, character.CurrentMap, character.LevelUpPoints), Is.EqualTo(((Character?)null, this.World.SecondMap.Definition, 300)));
    }

    /// <summary>Who has no character can't reset one. That's told before anything about the settings.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoCharacterAsync()
    {
        this.UseSettings(null);
        var character = this.Bob.SelectedCharacter!;
        await new LogoutAction().LogoutAsync(this.Bob, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
        Log(this.Bob);
        await new ResetCharacterAction().ResetCharacterAsync(this.Bob, this.CreateNpc(371)).ConfigureAwait(false);
        Assert.That(Log(this.Bob), Does.EndWith("You haven't entered the game yet."));
        await new ResetCharacterAction().ResetCharacterAsync(this.Bob).ConfigureAwait(false);
        Assert.That(Log(this.Bob), Is.EqualTo("BlueNormal: Close all windows before you reset."));
        Assert.That(character.Attributes.Single(x => x.Definition == Stats.Resets).Value, Is.EqualTo(2f));
    }

    /// <summary>An NPC does the same as the command, and says everything itself.</summary>
    /// <param name="number">The number of the NPC.</param>
    /// <param name="level">The needed level.</param>
    /// <param name="logOut">Whether the player goes back to its characters.</param>
    /// <param name="log">What the client is told.</param>
    /// <param name="resets">The resets after it.</param>
    /// <returns>The task.</returns>
    [TestCase(371, 400, false, "money 499|stats|level 10", 3)]
    [TestCase(371, 401, false, "says You need level 401 for a reset.", 2)]
    [TestCase(371, 400, true, "money 499|stats|level 10|*|logout BackToCharacterSelection", 3)]
    [TestCase(372, 400, false, "window NpcDialog", 2)]
    [TestCase(408, 400, false, "", 2)]
    public async Task NpcAsync(int number, int level, bool logOut, string log, int resets)
    {
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, ResetCharacterNpcPlugin>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, GatekeeperNpcPlugin>();
        this.UseSettings(new() { RequiredLevel = level, MultiplyRequiredMoneyByResetCount = false, MoveHome = logOut, LogOut = logOut });
        var character = this.Bob.SelectedCharacter!;
        var npc = this.CreateNpc((short)number);
        Log(this.Bob);
        await new TalkNpcAction().TalkToNpcAsync(this.Bob, npc).ConfigureAwait(false);
        Assert.That(Log(this.Bob), Does.Match($"^{System.Text.RegularExpressions.Regex.Escape(log).Replace("\\*", ".*", StringComparison.Ordinal)}$"));
        Assert.That(character.Attributes.Single(x => x.Definition == Stats.Resets).Value, Is.EqualTo((float)resets));
        Assert.That(this.Bob.PlayerState.CurrentState, Is.EqualTo(logOut ? PlayerState.Authenticated : number == 371 ? PlayerState.EnteredWorld : PlayerState.NpcDialogOpened));
    }

    /// <summary>The rules of HNMO get to know the NPC.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnRulesOfNpcAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, ResetCharacterNpcPlugin>();
        var (rules, npc) = (new OwnRules(), this.CreateNpc(371));
        this.World.ResetRules = rules;
        await new TalkNpcAction().TalkToNpcAsync(this.Bob, npc).ConfigureAwait(false);
        Assert.That(rules.Npcs, Is.EqualTo(new[] { npc }));
    }

    /// <inheritdoc />
    protected override void Prepare()
    {
        this.Add<ResetChatCommandPlugIn>();
        this.Add<ResetInfoChatCommandPlugIn>();
        this.Add<ResetStatsChatCommandPlugIn>();
        this.Add<GetResetsChatCommandPlugIn>();
        this.Add<SetResetsChatCommandPlugIn>();
        this._strength = new() { Id = Stats.BaseStrength.Id, Designation = "Strength" };
        this._energy = new() { Id = Stats.BaseEnergy.Id, Designation = "Energy" };
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(this._strength, 10, true) { Id = Guid.NewGuid() });
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(this._energy, 20, true) { Id = Guid.NewGuid() });
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(Stats.Level), 1, false) { Id = Guid.NewGuid() });
        foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 80f), (Stats.PointsPerReset, 50f) })
        {
            this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });
        }

        var home = (Model.GameMapDefinition)this.World.SecondMap.Definition;
        home.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = home, X1 = 5, X2 = 5, Y1 = 6, Y2 = 6 });
        home.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = home, X1 = 7, X2 = 7, Y1 = 8, Y2 = 8, IsSpawnGate = true });
        this.World.Class.HomeMap = home;
        this._jewel = ModelBuilder.Definition();
        (this._jewel.Name, this._jewel.Width, this._jewel.Height, this._jewel.Durability) = ("Jewel", 1, 1, 30);
    }

    /// <inheritdoc />
    protected override void Prepare(Model.Character character)
    {
        (character.LevelUpPoints, character.Experience) = (30, 5);
        character.Inventory!.Money = 500;
        foreach (var (attribute, value) in new[] { (this._strength, 200f), (this._energy, 100f), (ModelBuilder.Stored(Stats.Level), 400f), (ModelBuilder.Stored(Stats.Resets), 2f) })
        {
            character.Attributes.Add(new Model.StatAttribute(attribute, value) { Id = Guid.NewGuid() });
        }
    }

    private static string Describe(Player player)
    {
        var (character, attributes) = (player.SelectedCharacter!, player.Attributes!);
        return $"level {attributes[Stats.Level]}, {character.Experience} exp, {attributes[Stats.Resets]} resets, {character.LevelUpPoints} points, "
            + $"{attributes[Stats.BaseStrength]} str, {attributes[Stats.BaseEnergy]} ene, {player.Money} zen";
    }

    private void UseSettings(ResetConfiguration? settings)
    {
        (this._reset.Configuration, this._stats.Configuration) = (settings, null);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._reset);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._stats);
    }

    private NonPlayerCharacter CreateNpc(short number)
        => new(new Model.MonsterSpawnArea(), new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.NpcDialog, Number = number, Designation = "Keeper" }, this.World.FirstMap) { Position = new(101, 100) };

    private async Task CheckInactiveAsync()
    {
        foreach (var (player, message) in new[] { (this.Bob, "/resetinfo"), (this.Admin, "/getresets"), (this.Admin, "/setresets 1") })
        {
            Assert.That(await this.WriteAsync(player, message).ConfigureAwait(false), Is.EqualTo("BlueNormal: Resets aren't active now."));
        }
    }

    private async Task<Item> GiveAsync(byte slot, int pieces)
    {
        var item = ModelBuilder.Item(this._jewel);
        item.Durability = pieces;
        Assert.That(await this.Bob.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        Log(this.Bob);
        return item;
    }

    private sealed class OwnRules : IResetRules
    {
        public List<Player> Players { get; } = [];

        public List<NonPlayerCharacter?> Npcs { get; } = [];

        public ValueTask<bool> TryResetAsync(Player player, NonPlayerCharacter? npc)
        {
            this.Players.Add(player);
            this.Npcs.Add(npc);
            return new(true);
        }
    }
}
