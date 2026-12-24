// <copyright file="ChatCommandTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;

/// <summary>Has a game master, Admin, and a player, Bob, who write commands.</summary>
internal abstract class ChatCommandTestBase
{
    private readonly ChatMessageAction _action = new();

    /// <summary>Gets the world.</summary>
    protected PlayerWorld World { get; private set; } = null!;

    /// <summary>Gets the game master.</summary>
    protected Player Admin { get; private set; } = null!;

    /// <summary>Gets the player.</summary>
    protected Player Bob { get; private set; } = null!;

    /// <summary>Lets both enter the world.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpWorldAsync()
    {
        this.World = new();
        this.Prepare();
        this.Admin = await this.EnterAsync("Admin").ConfigureAwait(false);
        this.Admin.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        this.Bob = await this.EnterAsync("Bob").ConfigureAwait(false);
        Log(this.Admin);
    }

    /// <summary>Lets both leave. No error was logged.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownWorldAsync()
    {
        await this.Admin.DisposeAsync().ConfigureAwait(false);
        await this.Bob.DisposeAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Takes what the client of a player was told, except for who goes away.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The lines, separated by |.</returns>
    protected static string Log(Player player) => string.Join('|', ((PlayerViews)player.ViewPlugIns).TakeLog().Where(x => !x.EndsWith(" gone", StringComparison.Ordinal)));

    /// <summary>Prepares the world before somebody comes.</summary>
    protected virtual void Prepare()
    {
    }

    /// <summary>Prepares a character before it comes.</summary>
    /// <param name="character">The character.</param>
    protected virtual void Prepare(HNMO.Persistence.BasicModel.Character character)
    {
    }

    /// <summary>Makes a command known.</summary>
    /// <typeparam name="T">The type of the command.</typeparam>
    protected void Add<T>()
        where T : class, IChatCommandPlugIn => this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, T>();

    /// <summary>Lets a player write something.</summary>
    /// <param name="player">The player.</param>
    /// <param name="message">What it writes.</param>
    /// <returns>What its client is told.</returns>
    protected async Task<string> WriteAsync(Player player, string message)
    {
        await this._action.ChatMessageAsync(player, player.Name, message, false).ConfigureAwait(false);
        return Log(player);
    }

    /// <summary>Lets somebody enter the world.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The player.</returns>
    protected async Task<Player> EnterAsync(string name)
    {
        var character = this.World.Character();
        character.Name = name;
        this.Prepare(character);
        var (player, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        this.World.Players.Add(player);
        return player;
    }
}
