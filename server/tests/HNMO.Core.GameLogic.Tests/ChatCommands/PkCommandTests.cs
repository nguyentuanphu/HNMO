// <copyright file="PkCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests for the commands which make outlaws, and which clear them.</summary>
[TestFixture]
internal sealed class PkCommandTests : ChatCommandTestBase
{
    private readonly PkClearChatCommandPlugIn _clear = new();

    private (HeroState State, int Seconds, int Murders) Status
        => (this.Bob.SelectedCharacter!.State, this.Bob.SelectedCharacter.StateRemainingSeconds, this.Bob.SelectedCharacter.PlayerKillCount);

    /// <summary>The points depend on the realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="level">The level.</param>
    /// <param name="state">The new state.</param>
    /// <param name="seconds">The points.</param>
    /// <param name="minutes">The same in minutes.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix, 1, HeroState.PlayerKillWarning, 10_800, 180)]
    [TestCase(RealmKind.SeasonSix, 2, HeroState.PlayerKiller1stStage, 21_600, 360)]
    [TestCase(RealmKind.SeasonSix, 3, HeroState.PlayerKiller2ndStage, 32_400, 540)]
    [TestCase(RealmKind.Classic, 3, HeroState.PlayerKiller2ndStage, 32_400, 540)]
    [TestCase(RealmKind.Arena, 3, HeroState.PlayerKiller2ndStage, 32_400, 540)]
    [TestCase(RealmKind.SeasonNine, 1, HeroState.PlayerKillWarning, 21_600, 360)]
    [TestCase(RealmKind.SeasonNine, 2, HeroState.PlayerKiller1stStage, 64_800, 1080)]
    [TestCase(RealmKind.SeasonNine, 3, HeroState.PlayerKiller2ndStage, 90_000, 1500)]
    [TestCase(RealmKind.SeasonNine, 0, HeroState.Normal, 0, 0)]
    [TestCase(RealmKind.SeasonSix, -1, HeroState.LightHero, 3_600, 60)]
    [TestCase(RealmKind.SeasonSix, -2, HeroState.Hero, 3_600, 60)]
    public async Task MakeOutlawAsync(RealmKind realm, int level, HeroState state, int seconds, int minutes)
    {
        this.Add<PkChatCommandPlugIn>();
        this.World.OutlawRules = OutlawRules.For(realm);
        Assert.That(await this.WriteAsync(this.Admin, $"/pk Bob {level} 4").ConfigureAwait(false), Does.Contain($"BlueNormal: /pk: Bob now has the state {state} with 4 murders for {minutes} minutes."));
        Assert.That(this.Status, Is.EqualTo((state, seconds, 4)));
    }

    /// <summary>With a wrong value nothing changes.</summary>
    /// <param name="values">The values.</param>
    /// <param name="expected">What the game master is told.</param>
    /// <returns>The task.</returns>
    [TestCase("Bob 4 1", "The stage must be between -2 and 3.")]
    [TestCase("Bob -3 1", "The stage must be between -2 and 3.")]
    [TestCase("Bob 1 0", "The number of murders must be higher than 0.")]
    [TestCase("Nobody 1 1", "There is no character Nobody.")]
    public async Task WrongValuesAsync(string values, string expected)
    {
        this.Add<PkChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, $"/pk {values}").ConfigureAwait(false), Is.EqualTo($"BlueNormal: {expected}"));
        Assert.That(this.Status, Is.EqualTo((HeroState.New, 0, 0)));
    }

    /// <summary>A player pays for each murder. Nothing is paid if it isn't possible.</summary>
    /// <param name="message">The message.</param>
    /// <param name="murders">The number of murders.</param>
    /// <param name="price">The price for each.</param>
    /// <param name="expected">What the player is told; <c>null</c> if the murders are cleared.</param>
    /// <param name="money">The money after it.</param>
    /// <returns>The task.</returns>
    [TestCase("/pkclear", 2, 250, null, 0)]
    [TestCase("/pkclear bob", 2, 100, null, 300)]
    [TestCase("/pkclear", 0, 100, null, 400)]
    [TestCase("/pkclear", 1, -5, null, 500)]
    [TestCase("/pkclear", 3, 167, "You don't have enough Zen to go on.", 500)]
    [TestCase("/pkclear", 3, int.MaxValue, "You don't have enough Zen to go on.", 500)]
    [TestCase("/pkclear Admin", 1, 1, "You can only clear your own murders.", 500)]
    public async Task PayAsync(string message, int murders, int price, string? expected, int money)
    {
        this.AddClear(price);
        this.Bob.TryAddMoney(500);
        this.MakeOutlaw(HeroState.PlayerKillWarning, 100, murders);
        Log(this.Bob);
        var log = await this.WriteAsync(this.Bob, message).ConfigureAwait(false);
        Assert.That(log, Does.Contain($"BlueNormal: {expected ?? "/pkclear: The murders of Bob have been cleared."}"));
        Assert.That((this.Bob.Money, this.Status), Is.EqualTo((money, expected is null ? (HeroState.Normal, 0, 0) : (HeroState.PlayerKillWarning, 100, murders))));
    }

    /// <summary>Who isn't an outlaw pays nothing. The command can also be only for game masters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusePlayerAsync()
    {
        this.AddClear(100);
        Assert.That(await this.WriteAsync(this.Bob, "/pkclear").ConfigureAwait(false), Is.EqualTo("BlueNormal: You are not a player killer."));
        this._clear.Configuration!.AllowRegularPlayers = false;
        this.MakeOutlaw(HeroState.PlayerKillWarning, 100, 1);
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Bob, "/pkclear").ConfigureAwait(false), Is.EqualTo("BlueNormal: Only game masters can use this command for others."));
        Assert.That(this.Status, Is.EqualTo((HeroState.PlayerKillWarning, 100, 1)));
    }

    /// <summary>A game master clears the murders of a player for free.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClearForFreeAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(this._clear);
        Assert.That(await this.WriteAsync(this.Admin, "/pkclear Bob").ConfigureAwait(false), Is.EqualTo("BlueNormal: Bob is not a player killer."));
        this.MakeOutlaw(HeroState.PlayerKiller2ndStage, 100, 9);
        Log(this.Bob);
        Log(this.Admin);
        Assert.That(await this.WriteAsync(this.Admin, "/pkclear Bob").ConfigureAwait(false), Does.Contain("BlueNormal: /pkclear: The murders of Bob have been cleared."));
        Assert.That(Log(this.Bob), Does.Contain("BlueNormal: A game master has cleared your murders."));
        Assert.That(this.Status, Is.EqualTo((HeroState.Normal, 0, 0)));
        Assert.That((this._clear.Configuration!.AllowRegularPlayers, this._clear.Configuration.ZenCostPerKill), Is.EqualTo((true, 5_000_000)));
    }

    private void MakeOutlaw(HeroState state, int seconds, int murders)
    {
        var character = this.Bob.SelectedCharacter!;
        (character.State, character.StateRemainingSeconds, character.PlayerKillCount) = (state, seconds, murders);
    }

    private void AddClear(int price)
    {
        this._clear.Configuration = new() { ZenCostPerKill = price };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(this._clear);
    }
}
