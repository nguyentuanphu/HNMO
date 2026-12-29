// <copyright file="LmsEventState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System.Threading;

/// <summary>Thread-safe runtime state machine for Last Man Standing (LMS).</summary>
public sealed class LmsEventState
{
    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _alive = [];
    private readonly Dictionary<Guid, string> _names = [];
    private bool _isRegistering;
    private bool _isActive;
    private Guid? _lastWinnerId;
    private string? _lastWinnerName;

    /// <summary>Gets a value indicating whether registration is currently open.</summary>
    public bool IsRegistering
    {
        get
        {
            lock (this._lock)
            {
                return this._isRegistering;
            }
        }
    }

    /// <summary>Gets a value indicating whether a match is currently active.</summary>
    public bool IsActive
    {
        get
        {
            lock (this._lock)
            {
                return this._isActive;
            }
        }
    }

    /// <summary>Gets the number of active/registered survivors.</summary>
    public int SurvivorCount
    {
        get
        {
            lock (this._lock)
            {
                return this._alive.Count;
            }
        }
    }

    /// <summary>Gets the last winner character ID.</summary>
    public Guid? LastWinnerId
    {
        get
        {
            lock (this._lock)
            {
                return this._lastWinnerId;
            }
        }
    }

    /// <summary>Gets the last winner character name.</summary>
    public string? LastWinnerName
    {
        get
        {
            lock (this._lock)
            {
                return this._lastWinnerName;
            }
        }
    }

    /// <summary>Opens LMS registration.</summary>
    /// <returns><c>true</c> if opened.</returns>
    public bool TryOpenRegistration()
    {
        lock (this._lock)
        {
            if (this._isRegistering || this._isActive)
            {
                return false;
            }

            this._alive.Clear();
            this._names.Clear();
            this._lastWinnerId = null;
            this._lastWinnerName = null;
            this._isRegistering = true;
            return true;
        }
    }

    /// <summary>Registers a participant during registration.</summary>
    /// <param name="characterId">The participant character ID.</param>
    /// <param name="characterName">The participant character name.</param>
    /// <returns><c>true</c> if newly registered.</returns>
    public bool TryJoin(Guid characterId, string characterName)
    {
        lock (this._lock)
        {
            if (!this._isRegistering || !this._alive.Add(characterId))
            {
                return false;
            }

            this._names[characterId] = characterName;
            return true;
        }
    }

    /// <summary>Starts the LMS match if at least <paramref name="minPlayers"/> joined.</summary>
    /// <param name="minPlayers">Minimum players required.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStart(int minPlayers)
    {
        lock (this._lock)
        {
            if (!this._isRegistering || this._alive.Count < Math.Max(1, minPlayers))
            {
                this._isRegistering = false;
                return false;
            }

            this._isRegistering = false;
            this._isActive = true;
            return true;
        }
    }

    /// <summary>Records an elimination and returns the winner when only one survivor remains.</summary>
    /// <param name="characterId">The eliminated character ID.</param>
    /// <returns>The winning survivor tuple, or <c>null</c> if the match continues or has no winner.</returns>
    public (Guid CharacterId, string CharacterName)? RecordElimination(Guid characterId)
    {
        lock (this._lock)
        {
            if (!this._isActive || !this._alive.Remove(characterId))
            {
                return null;
            }

            if (this._alive.Count != 1)
            {
                return null;
            }

            var winnerId = this._alive.First();
            var winnerName = this._names.GetValueOrDefault(winnerId, string.Empty);
            this._isActive = false;
            this._lastWinnerId = winnerId;
            this._lastWinnerName = winnerName;
            return (winnerId, winnerName);
        }
    }

    /// <summary>Ends the LMS event immediately.</summary>
    public void Stop()
    {
        lock (this._lock)
        {
            this._isRegistering = false;
            this._isActive = false;
        }
    }
}
