// <copyright file="PlayerViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Collections.Concurrent;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Party;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Writes down what the client of a player is told.</summary>
internal sealed partial class PlayerViews : ICustomPlugInContainer<IViewPlugIn>, IObjectMovedPlugIn, IMapChangePlugIn, IUpdateMoneyPlugIn,
    INewPlayersInScopePlugIn, IObjectsOutOfScopePlugIn, GameLogic.Views.IShowMessagePlugIn, IUpdateCharacterStatsPlugIn, IUpdateInventoryListPlugIn,
    IShowHitPlugIn, IObjectGotKilledPlugIn, IRespawnAfterDeathPlugIn, IUpdateStatsPlugIn, IShowEffectPlugIn, IActivateMagicEffectPlugIn, IDeactivateMagicEffectPlugIn,
    IItemDurabilityChangedPlugIn, IAddExperiencePlugIn, IUpdateLevelPlugIn, IUpdateCharacterHeroStatePlugIn,
    IUpdatePartyListPlugIn, IPartyMemberRemovedPlugIn, IPartyHealthViewPlugIn, IShowPartyRequestPlugIn,
    IShowTradeRequestPlugIn, IShowTradeRequestAnswerPlugIn, IChangeTradeButtonStatePlugIn, ISetTradeMoneyPlugIn, IRequestedTradeMoneyHasBeenSetPlugIn, ITradeFinishedPlugIn,
    IShowDuelRequestPlugIn, IShowDuelRequestResultPlugIn, IInitializeDuelPlugIn, IShowDuelScoreUpdatePlugIn, IDuelHealthUpdatePlugIn, IDuelFinishedPlugIn, IDuelEndedPlugIn,
    IDuelSpectatorAddedPlugIn, IDuelSpectatorRemovedPlugIn, IDuelSpectatorListUpdatePlugIn
{
    private readonly ConcurrentQueue<string> _log = new();

    /// <summary>Gets or sets the player.</summary>
    public Player Player { get; set; } = null!;

    /// <summary>Gets or sets what happens when the client gets its stats.</summary>
    public Func<ValueTask>? OnStats { get; set; }

    /// <summary>Gets or sets what happens when the client gets a hit.</summary>
    public Func<ValueTask>? OnHit { get; set; }

    /// <summary>Gets or sets what happens when the client gets a message.</summary>
    public Func<ValueTask>? OnMessage { get; set; }

    /// <summary>Gets or sets what is done when the money is shown.</summary>
    public Action? OnMoney { get; set; }

    /// <summary>Gets for each group of players who came whether they were new in the world.</summary>
    public List<bool> Spawned { get; } = [];

    /// <summary>Gets or sets a value indicating whether the client shows old values of the party.</summary>
    public bool IsPartyHealthOutdated { get; set; }

    /// <summary>Gets the number of times when the health of a duel was shown.</summary>
    public int DuelHealthUpdates { get; private set; }

    /// <summary>Gets or sets what the client waits for before it takes the health of the party.</summary>
    public Task PartyHealthAnswer { get; set; } = Task.CompletedTask;

    /// <summary>Gets what was written, without taking it.</summary>
    public IReadOnlyCollection<string> Lines => [.. this._log];

    /// <summary>Returns the entries since the last call.</summary>
    /// <returns>The entries.</returns>
    public string[] TakeLog()
    {
        var result = new List<string>();
        while (this._log.TryDequeue(out var entry))
        {
            result.Add(entry);
        }

        return [.. result];
    }

    /// <inheritdoc />
    public T? GetPlugIn<T>()
        where T : class, IViewPlugIn => this as T;

    /// <inheritdoc />
    public ValueTask UpdatePartyListAsync()
    {
        var members = this.Player.Party?.PartyList.Select(x => x.IsConnected ? x.Name : $"({x.Name})") ?? [];
        this._log.Enqueue($"party {string.Join(' ', members)}");
        return default;
    }

    /// <inheritdoc />
    public ValueTask PartyMemberRemovedAsync(byte index)
    {
        this._log.Enqueue($"party without {index}");
        return default;
    }

    /// <inheritdoc />
    public ValueTask ShowTradeRequestAsync(ITrader requester) => this.LogTrade($"with {requester.Name}?");

    /// <inheritdoc />
    public ValueTask ShowTradeRequestAnswerAsync(bool tradeAccepted) => this.LogTrade($"accepted {tradeAccepted}");

    /// <inheritdoc />
    public ValueTask ChangeTradeButtonStateAsync(TradeButtonState state) => this.LogTrade($"button {state}");

    /// <inheritdoc />
    public ValueTask SetTradeMoneyAsync(uint moneyAmount) => this.LogTrade($"for {moneyAmount}");

    /// <inheritdoc />
    public ValueTask RequestedTradeMoneyHasBeenSetAsync() => this.LogTrade("money set");

    /// <inheritdoc />
    public ValueTask TradeFinishedAsync(TradeResult tradeResult) => this.LogTrade($"{tradeResult}");

    /// <inheritdoc />
    public ValueTask ShowPartyRequestAsync(IPartyMember requester)
    {
        this._log.Enqueue($"party with {requester.Name}?");
        return default;
    }

    /// <inheritdoc />
    public bool IsHealthUpdateNeeded() => this.IsPartyHealthOutdated;

    /// <inheritdoc />
    public async ValueTask UpdatePartyHealthAsync()
    {
        this._log.Enqueue($"party health {string.Join(' ', this.Player.Party!.PartyList.Select(x => x.CurrentHealth))}");
        this.IsPartyHealthOutdated = false;
        await this.PartyHealthAnswer.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask ObjectMovedAsync(ILocateable movedObject, MoveType moveType)
        => this.Write($"{this.NameOf(movedObject)} {moveType} {movedObject.Position.X}/{movedObject.Position.Y}");

    /// <inheritdoc />
    public ValueTask MapChangeAsync() => this.Write("map");

    /// <inheritdoc />
    public ValueTask MapChangeFailedAsync() => this.Write("map failed");

    /// <inheritdoc />
    public ValueTask UpdateMoneyAsync()
    {
        this.OnMoney?.Invoke();
        return this.Write($"money {this.Player.Money}");
    }

    /// <inheritdoc />
    public ValueTask NewPlayersInScopeAsync(IEnumerable<Player> newObjects, bool isSpawned = true)
    {
        this.Spawned.Add(isSpawned);
        return this.Write(string.Join(",", newObjects.Select(this.NameOf).Order()) + " here");
    }

    /// <inheritdoc />
    public ValueTask ObjectsOutOfScopeAsync(IEnumerable<IIdentifiable> objects) => this.Write($"{objects.Count()} gone");

    /// <inheritdoc />
    public async ValueTask ShowMessageAsync(string message, MessageType messageType)
    {
        await this.Write($"{messageType}: {message}").ConfigureAwait(false);
        await (this.OnMessage?.Invoke() ?? default).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask UpdateCharacterStatsAsync()
    {
        await this.Write("stats").ConfigureAwait(false);
        await (this.OnStats?.Invoke() ?? default).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask UpdateInventoryListAsync() => this.Write("items");

    /// <inheritdoc />
    public async ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo)
    {
        await this.Write($"{this.NameOf(target)} hit {hitInfo.HealthDamage}+{hitInfo.ShieldDamage}{(hitInfo.CausesHitShock ? " shock" : string.Empty)}").ConfigureAwait(false);
        await (this.OnHit?.Invoke() ?? default).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask ObjectGotKilledAsync(IAttackable killedObject, IAttacker? killerObject)
        => this.Write($"{this.NameOf(killedObject)} dead by {(killerObject is null ? "nobody" : this.NameOf(killerObject))}");

    /// <inheritdoc />
    public ValueTask RespawnAsync() => this.Write($"back {this.Player.Position.X}/{this.Player.Position.Y}");

    /// <inheritdoc />
    public ValueTask UpdateStatsAsync(AttributeDefinition attribute, float value) => this.Write($"{attribute.Designation} {value}");

    /// <inheritdoc />
    public ValueTask ShowEffectAsync(IIdentifiable target, EffectType effectType) => this.Write($"{this.NameOf(target)} {effectType}");

    /// <inheritdoc />
    public ValueTask ActivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject) => this.Write($"{this.NameOf(affectedObject)} effect {effect.Id}");

    /// <inheritdoc />
    public ValueTask DeactivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject) => this.Write($"{this.NameOf(affectedObject)} effect {effect.Id} off");

    /// <inheritdoc />
    public ValueTask ItemDurabilityChangedAsync(Item item, bool causedByConsumption) => this.Write($"durability {item.Durability:0}{(causedByConsumption ? " by use" : string.Empty)}");

    /// <inheritdoc />
    public ValueTask AddExperienceAsync(int gainedExperience, IAttackable? killedObject, ExperienceType experienceType)
        => this.Write($"{experienceType} +{gainedExperience}{(killedObject is null ? string.Empty : " by a kill")}");

    /// <inheritdoc />
    public ValueTask UpdateLevelAsync() => this.Write($"level {this.Player.Attributes![Stats.Level]}");

    /// <inheritdoc />
    public ValueTask UpdateMasterLevelAsync() => this.Write($"master level {this.Player.Attributes![Stats.MasterLevel]}");

    /// <inheritdoc />
    public ValueTask UpdateCharacterHeroStateAsync(Player affectedPlayer) => this.Write($"{this.NameOf(affectedPlayer)} is {affectedPlayer.SelectedCharacter!.State}");

    private string NameOf(IIdentifiable obj) => obj == this.Player ? "me" : "other";

    private ValueTask Write(string entry)
    {
        this._log.Enqueue(entry);
        return default;
    }

    /// <inheritdoc />
    public ValueTask ShowDuelRequestAsync(Player requester) => this.LogDuel($"with {requester.Name}?");

    /// <inheritdoc />
    public ValueTask ShowDuelRequestResultAsync(DuelStartResult result, Player opponent) => this.LogDuel($"{result} {opponent.Name}");

    /// <inheritdoc />
    public ValueTask InitializeDuelAsync(DuelRoom duelRoom) => this.LogDuel($"room {duelRoom.Index}");

    /// <inheritdoc />
    public ValueTask UpdateScoreAsync(DuelRoom duelRoom) => this.LogDuel($"{duelRoom.Score.Requester}:{duelRoom.Score.Opponent}");

    /// <inheritdoc />
    public ValueTask UpdateHealthAsync(DuelRoom duelRoom)
    {
        this.DuelHealthUpdates++;
        return default;
    }

    /// <inheritdoc />
    public ValueTask DuelFinishedAsync(Player winner, Player loser) => this.LogDuel($"{winner.Name} beats {loser.Name}");

    /// <inheritdoc />
    public ValueTask DuelEndedAsync() => this.LogDuel("ended");

    /// <inheritdoc />
    public ValueTask SpectatorAddedAsync(Player spectator) => this.LogDuel($"+{spectator.Name}");

    /// <inheritdoc />
    public ValueTask SpectatorRemovedAsync(Player spectator) => this.LogDuel($"-{spectator.Name}");

    /// <inheritdoc />
    public ValueTask UpdateSpectatorListAsync(IList<Player> spectators) => this.LogDuel($"spectators {string.Join(' ', spectators.Select(x => x.Name))}");

    private ValueTask LogDuel(string text)
    {
        this._log.Enqueue($"duel {text}");
        return default;
    }

    private ValueTask LogTrade(string text)
    {
        this._log.Enqueue($"trade {text}");
        return default;
    }
}
