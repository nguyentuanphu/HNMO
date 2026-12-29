// <copyright file="SeasonNineEventState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.SeasonNine.Events;

using System.Threading;

/// <summary>Thread-safe runtime state for one Season 9 event.</summary>
/// <param name="kind">The event kind.</param>
public sealed class SeasonNineEventState(SeasonNineEventKind kind)
{
    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _participants = [];
    private SeasonNineEventPhase _phase = SeasonNineEventPhase.Idle;
    private DateTime? _startedAtUtc;
    private DateTime? _endsAtUtc;
    private string? _winnerName;

    /// <summary>Gets the event kind.</summary>
    public SeasonNineEventKind Kind { get; } = kind;

    /// <summary>Gets the current lifecycle phase.</summary>
    public SeasonNineEventPhase Phase
    {
        get
        {
            lock (this._lock)
            {
                return this._phase;
            }
        }
    }

    /// <summary>Gets the number of registered participants.</summary>
    public int ParticipantCount
    {
        get
        {
            lock (this._lock)
            {
                return this._participants.Count;
            }
        }
    }

    /// <summary>Gets the winner character or guild name from the last finished run.</summary>
    public string? WinnerName
    {
        get
        {
            lock (this._lock)
            {
                return this._winnerName;
            }
        }
    }

    /// <summary>Opens registration for this event.</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="registrationDuration">Registration window duration.</param>
    /// <returns><c>true</c> if transitioned to <see cref="SeasonNineEventPhase.Registering"/>.</returns>
    public bool TryOpenRegistration(DateTime utcNow, TimeSpan registrationDuration)
    {
        lock (this._lock)
        {
            if (this._phase is SeasonNineEventPhase.Registering or SeasonNineEventPhase.Active)
            {
                return false;
            }

            this._participants.Clear();
            this._winnerName = null;
            this._phase = SeasonNineEventPhase.Registering;
            this._startedAtUtc = utcNow;
            this._endsAtUtc = utcNow + registrationDuration;
            return true;
        }
    }

    /// <summary>Registers a participant character during <see cref="SeasonNineEventPhase.Registering"/>.</summary>
    /// <param name="characterId">The participant character ID.</param>
    /// <param name="maxParticipants">Maximum allowed participants.</param>
    /// <returns><c>true</c> if newly registered.</returns>
    public bool TryRegister(Guid characterId, int maxParticipants)
    {
        lock (this._lock)
        {
            if (this._phase != SeasonNineEventPhase.Registering || this._participants.Count >= maxParticipants)
            {
                return false;
            }

            return this._participants.Add(characterId);
        }
    }

    /// <summary>Transitions the event from <see cref="SeasonNineEventPhase.Registering"/> (or <see cref="SeasonNineEventPhase.Idle"/>) to <see cref="SeasonNineEventPhase.Active"/>.</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="duration">Battle duration.</param>
    /// <param name="minParticipants">Minimum required participants.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryActivate(DateTime utcNow, TimeSpan duration, int minParticipants)
    {
        lock (this._lock)
        {
            if (this._phase == SeasonNineEventPhase.Active || this._participants.Count < minParticipants)
            {
                return false;
            }

            this._phase = SeasonNineEventPhase.Active;
            this._startedAtUtc = utcNow;
            this._endsAtUtc = utcNow + duration;
            return true;
        }
    }

    /// <summary>Ends the event and records the optional winner name.</summary>
    /// <param name="winnerName">Winner character or guild name, if any.</param>
    /// <returns><c>true</c> if transitioned from an open phase to <see cref="SeasonNineEventPhase.Ended"/>.</returns>
    public bool TryEnd(string? winnerName = null)
    {
        lock (this._lock)
        {
            if (this._phase is SeasonNineEventPhase.Idle or SeasonNineEventPhase.Ended)
            {
                return false;
            }

            this._phase = SeasonNineEventPhase.Ended;
            this._winnerName = winnerName;
            return true;
        }
    }

    /// <summary>Returns a thread-safe snapshot of the event state.</summary>
    /// <returns>The snapshot tuple.</returns>
    public (SeasonNineEventPhase Phase, int Participants, DateTime? StartedAtUtc, DateTime? EndsAtUtc, string? WinnerName) Snapshot()
    {
        lock (this._lock)
        {
            return (this._phase, this._participants.Count, this._startedAtUtc, this._endsAtUtc, this._winnerName);
        }
    }
}
