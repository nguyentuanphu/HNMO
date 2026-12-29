// <copyright file="SeasonNineEventsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.SeasonNine.Events;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Coordinates Season 9 events: Acheron Guardian, Arca Battle, Chaos Castle Survival, and Tormented Square.</summary>
[Guid("B2500001-4E12-4F55-9A11-000000000009")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineEventsPlugIn_Name), Description = nameof(PlugInResources.SeasonNineEventsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SeasonNineEventsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<SeasonNineEventsConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private readonly ConcurrentDictionary<SeasonNineEventKind, SeasonNineEventState> _states = new();

    /// <inheritdoc />
    public SeasonNineEventsConfiguration? Configuration { get; set; }

    /// <summary>Finds the active <see cref="SeasonNineEventsPlugIn"/> on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The enabled plug-in, or <c>null</c> if disabled or not allowed on this realm.</returns>
    public static SeasonNineEventsPlugIn? Find(IGameContext context)
    {
        var plugIn = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<SeasonNineEventsPlugIn>();
        if (plugIn?.Configuration is not { Enabled: true } cfg)
        {
            return null;
        }

        return cfg.SeasonNineOnly && context.Realm != RealmKind.SeasonNine ? null : plugIn;
    }

    /// <summary>Parses a command key (<c>acheron</c>, <c>arcabattle</c>, <c>ccs</c>, <c>tsquare</c>) into a <see cref="SeasonNineEventKind"/>.</summary>
    /// <param name="eventKey">The event command key.</param>
    /// <param name="kind">The resolved event kind.</param>
    /// <returns><c>true</c> if recognized.</returns>
    public static bool TryParseEventKey(string? eventKey, out SeasonNineEventKind kind)
    {
        switch (eventKey?.Trim().ToLowerInvariant())
        {
            case "acheron":
                kind = SeasonNineEventKind.AcheronGuardian;
                return true;
            case "arcabattle":
                kind = SeasonNineEventKind.ArcaBattle;
                return true;
            case "ccs":
                kind = SeasonNineEventKind.ChaosCastleSurvival;
                return true;
            case "tsquare":
                kind = SeasonNineEventKind.TormentedSquare;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new SeasonNineEventsConfiguration();

    /// <summary>Determines whether <paramref name="kind"/> is allowed on <paramref name="realm"/>.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="kind">The event kind.</param>
    /// <returns><c>true</c> if enabled and allowed on <paramref name="realm"/>.</returns>
    public bool IsEventAllowed(RealmKind realm, SeasonNineEventKind kind)
    {
        var cfg = this.Configuration ?? new SeasonNineEventsConfiguration();
        if (!cfg.Enabled || (cfg.SeasonNineOnly && realm != RealmKind.SeasonNine))
        {
            return false;
        }

        return kind switch
        {
            SeasonNineEventKind.AcheronGuardian => cfg.AcheronGuardianEnabled,
            SeasonNineEventKind.ArcaBattle => cfg.ArcaBattleEnabled,
            SeasonNineEventKind.ChaosCastleSurvival => cfg.ChaosCastleSurvivalEnabled,
            SeasonNineEventKind.TormentedSquare => cfg.TormentedSquareEnabled,
            _ => false,
        };
    }

    /// <summary>Gets the runtime state for <paramref name="kind"/>.</summary>
    /// <param name="kind">The event kind.</param>
    /// <returns>The event state.</returns>
    public SeasonNineEventState GetState(SeasonNineEventKind kind)
        => this._states.GetOrAdd(kind, k => new SeasonNineEventState(k));

    /// <summary>Opens registration for <paramref name="kind"/> on <paramref name="realm"/>.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="kind">The event kind.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns><c>true</c> if opened.</returns>
    public bool TryOpenRegistration(RealmKind realm, SeasonNineEventKind kind, DateTime utcNow)
    {
        if (!this.IsEventAllowed(realm, kind))
        {
            return false;
        }

        var cfg = this.Configuration!;
        return this.GetState(kind).TryOpenRegistration(utcNow, TimeSpan.FromMinutes(Math.Max(1, cfg.RegistrationMinutes)));
    }

    /// <summary>Registers <paramref name="player"/> for <paramref name="kind"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">The event kind.</param>
    /// <returns><c>true</c> if registered.</returns>
    public bool TryRegister(Player player, SeasonNineEventKind kind)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.SelectedCharacter is not { } character || !this.IsEventAllowed(player.GameContext.Realm, kind))
        {
            return false;
        }

        var cfg = this.Configuration!;
        return this.GetState(kind).TryRegister(character.Id, Math.Max(1, cfg.MaxParticipants));
    }

    /// <summary>Activates <paramref name="kind"/> once minimum participants are met.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="kind">The event kind.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="duration">Optional duration override.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStart(RealmKind realm, SeasonNineEventKind kind, DateTime utcNow, TimeSpan? duration = null)
    {
        if (!this.IsEventAllowed(realm, kind))
        {
            return false;
        }

        var cfg = this.Configuration!;
        var minParticipants = kind switch
        {
            SeasonNineEventKind.AcheronGuardian => 1,
            SeasonNineEventKind.ArcaBattle => Math.Max(1, cfg.ArcaBattleMinParticipants),
            SeasonNineEventKind.ChaosCastleSurvival => Math.Max(1, cfg.ChaosCastleSurvivalMinParticipants),
            SeasonNineEventKind.TormentedSquare => Math.Max(1, cfg.TormentedSquareMinParticipants),
            _ => 1,
        };
        var length = duration ?? TimeSpan.FromMinutes(Math.Max(1, cfg.EventDurationMinutes));
        return this.GetState(kind).TryActivate(utcNow, length, minParticipants);
    }

    /// <summary>Ends <paramref name="kind"/> and records an optional winner name.</summary>
    /// <param name="kind">The event kind.</param>
    /// <param name="winnerName">Winner character or guild name.</param>
    /// <returns><c>true</c> if ended.</returns>
    public bool TryFinish(SeasonNineEventKind kind, string? winnerName = null)
        => this.GetState(kind).TryEnd(winnerName);

    /// <summary>Handles a Season 9 event chat command (<c>acheron</c>, <c>arcabattle</c>, <c>ccs</c>, <c>tsquare</c>).</summary>
    /// <param name="player">The player.</param>
    /// <param name="eventKey">The event command key.</param>
    /// <returns>Localized status message.</returns>
    public ValueTask<string> HandleCommandAsync(Player player, string eventKey)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!TryParseEventKey(eventKey, out var kind))
        {
            return new(player.GetText("Unknown Season 9 event.", "Sự kiện Season 9 không xác định."));
        }

        if (!this.IsEventAllowed(player.GameContext.Realm, kind))
        {
            return new(player.GetText($"{kind} is disabled on this realm.", $"{kind} đang tắt trên máy chủ này."));
        }

        var state = this.GetState(kind).Snapshot();
        return new(player.GetText(
            $"{kind}: {state.Phase} ({state.Participants} joined).",
            $"{kind}: {state.Phase} ({state.Participants} người tham gia)."));
    }

    /// <summary>Exchanges Battle Trophies at Sir Lesnar when Arca Battle is enabled on a Season 9 realm.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC interacted with.</param>
    /// <returns><c>true</c> if trophies were exchanged.</returns>
    public async ValueTask<bool> TryExchangeBattleTrophiesAsync(Player player, NonPlayerCharacter npc)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(npc);
        if (!this.IsEventAllowed(player.GameContext.Realm, SeasonNineEventKind.ArcaBattle) || player.Inventory is null)
        {
            return false;
        }

        var cfg = this.Configuration!;
        var required = Math.Max(1, cfg.BattleTrophiesRequired);
        var trophy = player.Inventory.Items.FirstOrDefault(i =>
            i.Definition is { } def
            && def.Group == cfg.BattleTrophyGroup
            && def.Number == cfg.BattleTrophyNumber
            && i.Durability >= required);
        if (trophy is null)
        {
            return false;
        }

        if (trophy.Durability > required)
        {
            lock (player.Inventory.ItemStorage)
            {
                trophy.Durability -= required;
            }
        }
        else
        {
            await player.Inventory.RemoveItemAsync(trophy).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(trophy).ConfigureAwait(false);
        }

        player.TryAddMoney(1_000_000);
        return true;
    }
}
