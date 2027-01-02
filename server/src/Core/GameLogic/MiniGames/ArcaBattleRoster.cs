// <copyright file="ArcaBattleRoster.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;

/// <summary>Lifecycle phase for an Arca Battle event instance.</summary>
public enum ArcaBattlePhase
{
    /// <summary>Event is idle and closed.</summary>
    Idle = 0,

    /// <summary>Guilds and members may register up to the 6×30 cap.</summary>
    Registration = 1,

    /// <summary>Battle is active; roster is locked.</summary>
    Battle = 2,

    /// <summary>Battle has ended and results are ready.</summary>
    Ended = 3,
}

/// <summary>
/// Thread-safe roster and phase state machine for the Arca Battle event (first slice of the ArcaBattle engine).
/// Enforces at most <see cref="MaxGuilds"/> guilds and <see cref="MaxMembersPerGuild"/> members per guild.
/// </summary>
public sealed class ArcaBattleRoster
{
    /// <summary>Maximum number of guilds allowed to register for one Arca Battle.</summary>
    public const int MaxGuilds = 6;

    /// <summary>Maximum number of members allowed per registered guild.</summary>
    public const int MaxMembersPerGuild = 30;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, HashSet<string>> _guilds = new(StringComparer.OrdinalIgnoreCase);
    private ArcaBattlePhase _phase = ArcaBattlePhase.Idle;

    /// <summary>Gets the current event phase.</summary>
    public ArcaBattlePhase Phase
    {
        get
        {
            lock (this._gate)
            {
                return this._phase;
            }
        }
    }

    /// <summary>Gets the number of currently registered guilds.</summary>
    public int GuildCount
    {
        get
        {
            lock (this._gate)
            {
                return this._guilds.Count;
            }
        }
    }

    /// <summary>Gets the total number of registered members across all guilds.</summary>
    public int TotalMemberCount
    {
        get
        {
            lock (this._gate)
            {
                var total = 0;
                foreach (var members in this._guilds.Values)
                {
                    total += members.Count;
                }

                return total;
            }
        }
    }

    /// <summary>Opens registration and clears any previous roster.</summary>
    public void OpenRegistration()
    {
        lock (this._gate)
        {
            this._guilds.Clear();
            this._phase = ArcaBattlePhase.Registration;
        }
    }

    /// <summary>Starts the battle if at least one guild is registered, locking the roster.</summary>
    /// <returns><c>true</c> if the battle started.</returns>
    public bool TryStartBattle()
    {
        lock (this._gate)
        {
            if (this._phase != ArcaBattlePhase.Registration || this._guilds.Count == 0)
            {
                return false;
            }

            this._phase = ArcaBattlePhase.Battle;
            return true;
        }
    }

    /// <summary>Ends an active battle.</summary>
    /// <returns><c>true</c> if the phase transitioned from <see cref="ArcaBattlePhase.Battle"/> to <see cref="ArcaBattlePhase.Ended"/>.</returns>
    public bool TryEndBattle()
    {
        lock (this._gate)
        {
            if (this._phase != ArcaBattlePhase.Battle)
            {
                return false;
            }

            this._phase = ArcaBattlePhase.Ended;
            return true;
        }
    }

    /// <summary>Resets the event back to <see cref="ArcaBattlePhase.Idle"/> and clears the roster.</summary>
    public void Reset()
    {
        lock (this._gate)
        {
            this._guilds.Clear();
            this._phase = ArcaBattlePhase.Idle;
        }
    }

    /// <summary>Attempts to register a member for a guild while registration is open.</summary>
    /// <param name="guildName">The guild name.</param>
    /// <param name="characterName">The character name.</param>
    /// <returns><c>true</c> if newly registered; <c>false</c> if closed, invalid, already registered, or at capacity.</returns>
    public bool TryRegister(string guildName, string characterName)
    {
        if (string.IsNullOrWhiteSpace(guildName) || string.IsNullOrWhiteSpace(characterName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (this._phase != ArcaBattlePhase.Registration)
            {
                return false;
            }

            if (!this._guilds.TryGetValue(guildName, out var members))
            {
                if (this._guilds.Count >= MaxGuilds)
                {
                    return false;
                }

                members = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                this._guilds[guildName] = members;
            }

            if (members.Count >= MaxMembersPerGuild)
            {
                return false;
            }

            return members.Add(characterName);
        }
    }

    /// <summary>Removes a registered member from their guild during registration.</summary>
    /// <param name="guildName">The guild name.</param>
    /// <param name="characterName">The character name.</param>
    /// <returns><c>true</c> if removed.</returns>
    public bool TryUnregister(string guildName, string characterName)
    {
        if (string.IsNullOrWhiteSpace(guildName) || string.IsNullOrWhiteSpace(characterName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (this._phase != ArcaBattlePhase.Registration || !this._guilds.TryGetValue(guildName, out var members))
            {
                return false;
            }

            var removed = members.Remove(characterName);
            if (removed && members.Count == 0)
            {
                this._guilds.Remove(guildName);
            }

            return removed;
        }
    }

    /// <summary>Gets the current member count for a guild.</summary>
    /// <param name="guildName">The guild name.</param>
    /// <returns>The member count, or 0 if not registered.</returns>
    public int GetMemberCount(string guildName)
    {
        lock (this._gate)
        {
            return this._guilds.TryGetValue(guildName, out var members) ? members.Count : 0;
        }
    }
}
