// <copyright file="OfflineTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Offline;

using System.Reflection;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Skills;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A character without a client at 102/100, next to the other player, and its settings.</summary>
internal abstract class OfflineTestBase : SkillUseTestBase
{
    /// <summary>Gets the character without a client.</summary>
    protected Attendant Offline { get; private set; } = null!;

    /// <summary>Gets its settings.</summary>
    protected IMuHelperSettings Settings { get; private set; } = null!;

    /// <summary>Gets the chosen settings by their names.</summary>
    protected Dictionary<string, object?> Values => ((Choice)this.Settings).Values;

    /// <summary>Brings such a character into the world.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpOfflineAsync()
    {
        foreach (var type in typeof(ItemConsumeAction).Assembly.GetTypes().Where(x => !x.IsAbstract && x.IsAssignableTo(typeof(IItemConsumeHandlerPlugIn))))
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint((IItemConsumeHandlerPlugIn)Activator.CreateInstance(type)!);
        }

        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        this.Settings = DispatchProxy.Create<IMuHelperSettings, Choice>();
        this.Offline = new(this.World);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await this.Offline.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        this.Offline.Account = new Model.Account { Id = Guid.NewGuid() };
        var character = this.World.Character(102, 100);
        character.Name = "Offline";
        character.Inventory!.Money = 10_000_000;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.CurrentMana), 100) { Id = Guid.NewGuid() });
        Assert.That(await this.Offline.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await this.Offline.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 1000f), (Stats.MaximumMana, 100f), (Stats.Level, 1f) })
        {
            this.Add(attribute, value, this.Offline);
        }

        this.Offline.Attributes![Stats.CurrentHealth] = 1000;
        this.Offline.Origin = this.Offline.Position;
        this.Views.TakeLog();
    }

    /// <summary>Ends it.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public ValueTask EndOfflineAsync() => this.Offline.DisposeAsync();

    /// <summary>Chooses settings.</summary>
    /// <param name="values">Their names and values.</param>
    protected void Set(params (string Name, object Value)[] values)
    {
        foreach (var (name, value) in values)
        {
            this.Values[name] = value;
        }
    }

    /// <summary>Settings which a test chooses. The others have their default values.</summary>
    internal class Choice : DispatchProxy
    {
        /// <summary>Gets the chosen values by the names of the properties.</summary>
        public Dictionary<string, object?> Values { get; } = [];

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => this.Values.TryGetValue(targetMethod!.Name[4..], out var value) ? value
                : targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }

    /// <summary>A character without a client which can be told where it began.</summary>
    /// <param name="game">The running game.</param>
    protected sealed class Attendant(IGameContext game) : OfflinePlayer(game)
    {
        /// <summary>Sets the place around which it hunts.</summary>
        public Point Origin
        {
            set => this.HuntingOrigin = value;
        }
    }
}
