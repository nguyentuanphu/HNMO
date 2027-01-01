// <copyright file="ViewTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer.RemoteView;
using HNMO.Persistence.BasicModel;
using HNMO.Persistence.InMemory;

/// <summary>Lets tests look at what the views send to a client.</summary>
internal abstract class ViewTestBase
{
    /// <summary>The version of Season 6.</summary>
    protected static readonly ClientVersion SeasonSix = new(6, 3, ClientLanguage.English);

    /// <summary>The version of the extended client of all realms.</summary>
    protected static readonly ClientVersion Extended = new(106, 3, ClientLanguage.English);

    /// <summary>The version of the classic realm.</summary>
    protected static readonly ClientVersion Classic = new(0, 97, ClientLanguage.English);

    /// <summary>The oldest version.</summary>
    protected static readonly ClientVersion Oldest = new(0, 75, ClientLanguage.English);

    /// <summary>Gets the server.</summary>
    protected PlayerWorld World { get; private set; } = null!;

    /// <summary>Gets the connection of the client.</summary>
    protected TestConnection Connection { get; set; } = null!;

    /// <summary>Gets the player.</summary>
    protected RemotePlayer Player { get; set; } = null!;

    /// <summary>Gets the account.</summary>
    protected Account Account { get; private set; } = null!;

    /// <summary>Gets the character which enters the world.</summary>
    protected Character Character { get; private set; } = null!;

    /// <summary>Connects a client.</summary>
    [SetUp]
    public void SetUp()
    {
        this.World = new();
        foreach (var type in typeof(RemotePlayer).Assembly.GetTypes().Where(x => !x.IsAbstract && x.IsAssignableTo(typeof(Core.PlugIns.IViewPlugIn)) && x.GetCustomAttribute<PlugInAttribute>() is not null))
        {
            typeof(PlugInManager).GetMethod(nameof(PlugInManager.RegisterPlugIn))!.MakeGenericMethod(typeof(Core.PlugIns.IViewPlugIn), type).Invoke(this.World.PlugInManager, null);
        }

        this.World.Class.FruitCalculation = DataModel.Configuration.FruitCalculationStrategy.Default;
        this.Character = this.World.Character(100, 110);
        this.SetStat(Stats.Level, 1);
        this.Account = new() { Id = Guid.NewGuid() };
        this.Account.Characters.Add(this.Character);
        this.Connection = new();
        this.Player = new(this.World, this.Connection, SeasonSix, this.World.Random) { Account = this.Account };
    }

    /// <summary>Ends the player.</summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await this.Player.DisposeAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Makes the bytes which hexadecimal digits describe.</summary>
    /// <param name="text">The digits.</param>
    /// <returns>The bytes.</returns>
    protected static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", string.Empty, StringComparison.Ordinal));

    /// <summary>Gets the code of a packet.</summary>
    /// <param name="packet">The packet.</param>
    /// <returns>The code as hexadecimal digits.</returns>
    protected static string CodeOf(byte[] packet) => $"{packet[packet[0] is 0xC2 or 0xC4 ? 3 : 2]:X2}";

    /// <summary>Makes something which was killed.</summary>
    /// <param name="id">Its number.</param>
    /// <param name="damage">The health it lost at last.</param>
    /// <param name="shieldDamage">The shield it lost at last.</param>
    /// <param name="killer">Who has killed it.</param>
    /// <returns>The object.</returns>
    protected static IAttackable Killed(ushort id, uint damage, uint shieldDamage, ICombatant killer)
    {
        var result = DispatchProxy.Create<IAttackable, KilledObject>();
        (((KilledObject)(object)result).Id, ((KilledObject)(object)result).LastDeath) = (id, new(killer, new(damage, shieldDamage, default), [], default));
        return result;
    }

    /// <summary>Gives the character a stat.</summary>
    /// <param name="attribute">The stat.</param>
    /// <param name="value">Its value.</param>
    protected void SetStat(HNMO.AttributeSystem.AttributeDefinition attribute, float value)
    {
        if (this.Character.Attributes.FirstOrDefault(x => x.Definition == attribute) is { } present)
        {
            this.Character.Attributes.Remove(present);
        }

        this.Character.Attributes.Add(new Persistence.BasicModel.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
    }

    /// <summary>Gives the class of the character an attribute which players can't change.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">Its value.</param>
    protected void SetBase(HNMO.AttributeSystem.AttributeDefinition attribute, float value)
        => this.World.Class.BaseAttributeValues.Add(new Persistence.BasicModel.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });

    /// <summary>Lets the character enter the world, and forgets what the client gets for it.</summary>
    /// <param name="version">The version of the client.</param>
    /// <returns>What the client got.</returns>
    protected async Task<List<byte[]>> EnterAsync(ClientVersion version)
    {
        this.Player.ClientVersion = version;
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await this.Player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await this.Player.EnterWorldAsync(this.Character).ConfigureAwait(false), Is.True);
        await this.WaitAsync().ConfigureAwait(false);
        return this.Connection.TakePackets();
    }

    /// <summary>Uses a view.</summary>
    /// <typeparam name="T">The view.</typeparam>
    /// <param name="action">Uses it.</param>
    /// <returns>What the client gets.</returns>
    protected async Task<List<byte[]>> ShowAsync<T>(Func<T, ValueTask> action)
        where T : class, Core.PlugIns.IViewPlugIn
    {
        var view = this.Player.ViewPlugIns.GetPlugIn<T>();
        Assert.That(view, Is.Not.Null);
        await action(view!).ConfigureAwait(false);
        return this.Connection.TakePackets();
    }

    /// <summary>Uses a view which sends one packet.</summary>
    /// <typeparam name="T">The view.</typeparam>
    /// <param name="action">Uses it.</param>
    /// <returns>The packet.</returns>
    protected async Task<byte[]> ShowOneAsync<T>(Func<T, ValueTask> action)
        where T : class, Core.PlugIns.IViewPlugIn
        => (await this.ShowAsync(action).ConfigureAwait(false)).Single();

    /// <summary>Lets everything end which the player does by itself, and what waits for a moment.</summary>
    protected async Task WaitAsync()
    {
        for (var i = 0; i < 3; i++)
        {
            await Task.Yield();
            if (this.World.Clock.RunningDelays == 0)
            {
                await Task.Delay(1).ConfigureAwait(false);
            }

            this.World.Clock.Advance(16);
        }

        await Task.Yield();
    }

    /// <summary>Something which was killed.</summary>
    internal class KilledObject : DispatchProxy
    {
        /// <summary>Gets or sets its number.</summary>
        public ushort Id { get; set; }

        /// <summary>Gets or sets its attributes.</summary>
        public ICombatAttributes? Attributes { get; set; }

        /// <summary>Gets or sets how it died.</summary>
        public DeathInformation? LastDeath { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "get_Id" => this.Id,
            "get_LastDeath" => this.LastDeath,
            "get_Attributes" when this.Attributes is not null => this.Attributes,
            _ => throw new NotSupportedException(targetMethod?.Name),
        };
    }
}
