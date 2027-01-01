// <copyright file="CastleSiegeSkillSwitch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Controls whether the seven Castle Siege skills (and master-tree upgrades replacing them)
/// are permitted on ordinary maps outside an active Castle Siege on map 30.
/// </summary>
public static class CastleSiegeSkillSwitch
{
    /// <summary>Map number of the Castle Siege battlefield (Valley of Loren).</summary>
    public const short CastleSiegeMapNumber = 30;

    /// <summary>State store section key for persisting the Castle Siege ordinary-map skill switch across restarts.</summary>
    public const string SettingsSectionKey = "castleSiegeSkillSwitch";

    /// <summary>The seven Castle Siege skill numbers governed by this switch.</summary>
    public static readonly IReadOnlySet<short> SiegeSkillNumbers = new HashSet<short>([44, 45, 46, 57, 73, 74, 269]);

    private const int MaximumReplacedSkills = 10;

    private static readonly ConditionalWeakTable<IGameContext, SwitchState> States = new();

    /// <summary>Determines whether <paramref name="skill"/> is one of the seven Castle Siege skills or a master-tree skill replacing one of them.</summary>
    /// <param name="skill">The skill definition.</param>
    /// <returns><c>true</c> if governed by the Castle Siege skill switch; otherwise <c>false</c>.</returns>
    public static bool IsSiegeSkill(Skill skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var current = skill;
        for (var i = 0; i <= MaximumReplacedSkills && current is not null; i++)
        {
            if (SiegeSkillNumbers.Contains(current.Number))
            {
                return true;
            }

            current = current.MasterDefinition?.ReplacedSkill;
        }

        return false;
    }

    /// <summary>Gets the host-configured ordinary-map toggle for <paramref name="gameContext"/> (off by default).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c> if the host enabled ordinary-map usage; otherwise <c>false</c>.</returns>
    public static bool GetConfiguredAllowOnOrdinaryMaps(IGameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        return States.TryGetValue(gameContext, out var state) && state.GetConfiguredAllow();
    }

    /// <summary>Gets the effective ordinary-map flag for <paramref name="gameContext"/> (always <c>false</c> on Classic).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c> if ordinary-map usage is currently allowed; otherwise <c>false</c>.</returns>
    public static bool GetEffectiveAllowOnOrdinaryMaps(IGameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        return gameContext.Realm != RealmKind.Classic && GetConfiguredAllowOnOrdinaryMaps(gameContext);
    }

    /// <summary>Sets the optional notification callback invoked on login and whenever the host changes the toggle.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="notifier">The callback receiving the player and effective allowed flag, or <c>null</c> to clear it.</param>
    public static void SetNotifier(IGameContext gameContext, Func<Player, bool, ValueTask>? notifier)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        var state = States.GetOrCreateValue(gameContext);
        state.SetNotifier(notifier);
    }

    /// <summary>Configures durable persistence for the toggle on <paramref name="gameContext"/> and loads any previously saved value.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="fileName">Optional state file name.</param>
    public static void ConfigurePersistence(IGameContext gameContext, IHnmoStateStore stateStore, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(stateStore);
        var state = States.GetOrCreateValue(gameContext);
        state.SetPersistence(stateStore, fileName);
        var saved = stateStore.Read<SwitchSettings>(fileName, SettingsSectionKey);
        if (saved is not null)
        {
            state.SetConfiguredAllow(saved.AllowOnOrdinaryMaps);
        }
    }

    /// <summary>Updates the host toggle for <paramref name="gameContext"/>, persists it when configured, and notifies all connected players with the new effective flag.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="allow">Whether to allow the governed skills on ordinary maps (ignored/overridden to <c>false</c> on Classic).</param>
    /// <returns>The effective allowed flag after applying the change.</returns>
    public static async ValueTask<bool> SetAllowOnOrdinaryMapsAsync(IGameContext gameContext, bool allow)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        var state = States.GetOrCreateValue(gameContext);
        state.SetConfiguredAllow(allow);
        state.Persist(allow);

        var effective = GetEffectiveAllowOnOrdinaryMaps(gameContext);
        if (state.GetNotifier() is { } notifier)
        {
            foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
            {
                await notifier(player, effective).ConfigureAwait(false);
            }
        }

        return effective;
    }

    /// <summary>Sends the current effective allowed flag to <paramref name="player"/> when a notifier is configured.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static ValueTask NotifyPlayerAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (States.TryGetValue(player.GameContext, out var state) && state.GetNotifier() is { } notifier)
        {
            return notifier(player, GetEffectiveAllowOnOrdinaryMaps(player.GameContext));
        }

        return default;
    }

    /// <summary>Checks whether <paramref name="player"/> may currently use <paramref name="skill"/> under the Castle Siege skill switch.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill definition.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    public static bool CanUseSkill(Player player, Skill skill)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(skill);
        if (!IsSiegeSkill(skill))
        {
            return true;
        }

        if (GetEffectiveAllowOnOrdinaryMaps(player.GameContext))
        {
            return true;
        }

        return player.CurrentMap?.Definition.Number == CastleSiegeMapNumber
            && CastleSiegePlugIn.GetContext(player.GameContext)?.IsEventRunning == true;
    }

    private sealed class SwitchSettings
    {
        public bool AllowOnOrdinaryMaps { get; set; }
    }

    private sealed class SwitchState
    {
        private int _configuredAllow;
        private Func<Player, bool, ValueTask>? _notifier;
        private IHnmoStateStore? _store;
        private string? _fileName;

        public bool GetConfiguredAllow() => Volatile.Read(ref this._configuredAllow) != 0;

        public void SetConfiguredAllow(bool allow) => Volatile.Write(ref this._configuredAllow, allow ? 1 : 0);

        public Func<Player, bool, ValueTask>? GetNotifier() => Volatile.Read(ref this._notifier);

        public void SetNotifier(Func<Player, bool, ValueTask>? notifier) => Volatile.Write(ref this._notifier, notifier);

        public void SetPersistence(IHnmoStateStore store, string? fileName)
        {
            Volatile.Write(ref this._store, store);
            Volatile.Write(ref this._fileName, fileName);
        }

        public void Persist(bool allow)
        {
            if (Volatile.Read(ref this._store) is { } store)
            {
                var file = Volatile.Read(ref this._fileName);
                store.Update<SwitchSettings>(file, SettingsSectionKey, _ => new SwitchSettings { AllowOnOrdinaryMaps = allow });
            }
        }
    }
}
