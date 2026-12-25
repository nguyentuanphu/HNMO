// <copyright file="DeveloperHub.Confirmation.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Since when a paid plan couldn't be confirmed by the hub. When in doubt a paying host keeps the plan: a computer that was
/// switched off, a restored backup, a wrong clock or a file that can't be read never count as days offline.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>How long a program that just started waits for its own first try to reach the hub before older notes count.</summary>
    private static readonly TimeSpan FirstTryWait = TimeSpan.FromHours(2);

    /// <summary>How long a first use on this computer that couldn't be noted waits for the next try.</summary>
    private static readonly TimeSpan NewComputerNoteInterval = TimeSpan.FromMinutes(5);

    /// <summary>How long this program has to run on until a clock that jumped ahead counts: by then it was put right, not wrong.</summary>
    private static readonly TimeSpan ClockJumpWait = TimeSpan.FromDays(1);

    /// <summary>
    /// A clock that is this much further ahead than when the wait began jumped (again): the wait begins anew. More than a computer
    /// that sleeps every night or over a weekend is behind, so its clock counts after a day of running.
    /// </summary>
    private static readonly TimeSpan ClockJump = TimeSpan.FromDays(3);

    private static readonly Lock ClockLock = new();
    private static (DateTime Utc, long Tick)? _hubContactBegan;
    private static (DateTime Utc, long Tick)? _steadyClock;
    private static (long Tick, TimeSpan By)? _clockAheadSince;
    private static long _tickOffsetForTests;
    private static NewComputerUse? _newComputerUse;

    /// <summary>
    /// Says that this program just started: what an earlier run (or a restored backup) noted about the hub being out of reach
    /// counts again once a try of this run failed, too.
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    public static void BeginHubContact(DateTime nowUtc)
    {
        lock (ClockLock)
        {
            _hubContactBegan = _steadyClock = (nowUtc, RunTick);
            _clockAheadSince = null;
        }
    }

    /// <summary>
    /// The time for what a clock that jumps ahead while this program runs must not end: it goes on steadily from the start of the
    /// program. After a day of running the computer's clock counts, so the day follows a corrected clock.
    /// </summary>
    /// <param name="nowUtc">The time now, by this computer's clock.</param>
    /// <returns>The time; never later than <paramref name="nowUtc"/>.</returns>
    public static DateTime SteadyNow(DateTime nowUtc)
    {
        lock (ClockLock)
        {
            if (_steadyClock is not { } clock)
            {
                return nowUtc;
            }

            var tick = RunTick;
            var steady = clock.Utc.AddMilliseconds(tick - clock.Tick);
            if (nowUtc - steady <= ClockTolerance)
            {
                _clockAheadSince = null;
                return nowUtc;
            }

            if (_clockAheadSince is not { } since || nowUtc - steady - since.By > ClockJump)
            {
                _clockAheadSince = since = (tick, nowUtc - steady);
            }

            if (tick - since.Tick < ClockJumpWait.TotalMilliseconds)
            {
                return steady;
            }

            (_steadyClock, _clockAheadSince) = ((nowUtc, tick), null);
            return nowUtc;
        }
    }

    /// <summary>Since when the hub couldn't confirm the plan, by this computer's clock.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The first failed try since the last confirmation; <c>null</c> when nothing is overdue.</returns>
    public static DateTime? PlanUnconfirmedSince(string? licenceFile, DateTime nowUtc)
    {
        var state = NoteHubSwitchedOff(ReadState(), nowUtc);
        var newHere = NewComputerNoted(licenceFile, nowUtc, state);

        // Long without a try (the computer slept) or from before the plan was used on this computer: those days don't count.
        var noted = state.FirstHubUnreachableUtc is { } first && first <= nowUtc && !(first < newHere)
            && !(Url.Length > 0 && nowUtc - state.LastHubFailedUtc >= LicenceHighWaterStore.TryGap)
                ? first
                : (DateTime?)null;
        if (StoredRecordOf(licenceFile) is not { } record)
        {
            return noted;
        }

        if (Url.Length == 0 && StateFile is not null)
        {
            // Switched off on purpose: no try will ever fail, so the days are noted here.
            var now = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc));
            if (LicenceHighWaterStore.IsNoteDue(record, now))
            {
                LicenceHighWaterStore.MarkUnconfirmed(record.LicenceId, record.MachineId, now);
                record = StoredRecordOf(licenceFile) ?? record;
            }
        }

        var since = record.UnconfirmedSinceUtc?.UtcDateTime;

        // Either of the two places can come from an older backup: a later confirmation in the other one ends its note.
        if (since > nowUtc || since < newHere || nowUtc - record.LastTriedUtc?.UtcDateTime >= LicenceHighWaterStore.TryGap
            || (string.Equals(state.HeartbeatLicenceId, record.LicenceId, StringComparison.Ordinal) && state.LastHeartbeatUtc is { } confirmed && confirmed > since && confirmed <= nowUtc))
        {
            since = null;
        }

        if (record.LastLocalUtc is { } local && local.UtcDateTime >= noted && local.UtcDateTime <= nowUtc)
        {
            noted = null;
        }

        return since is null || noted < since ? noted ?? since : since;
    }

    /// <summary>Whether the plan went without a confirmation for <see cref="HubOfflineGraceDays"/> days.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns><c>true</c> only when that is certain.</returns>
    public static bool IsPlanConfirmationOverdue(string? licenceFile, DateTime nowUtc)
        => PlanUnconfirmedSince(licenceFile, nowUtc) is { } since
            && nowUtc - since >= TimeSpan.FromDays(HubOfflineGraceDays)
            && !IsFirstTryPending();

    /// <summary>Whether a saved confirmation of the plan exists but can't be used (damaged, unreadable, from another computer).</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <returns><c>true</c>, if so; the plan stays on and is confirmed again at the next contact.</returns>
    public static bool IsPlanRecordUnusable(string? licenceFile)
        => LicenceIdOf(licenceFile)?.Trim() is { Length: > 0 } id
            && LicenceHighWaterStore.ReadCached(id, CurrentMachine) is { Exists: true, IsValid: false };

    /// <summary>
    /// The day a licence's end is compared with. Where this computer's clock and the hub's signed time disagree, the one which
    /// leaves the licence valid counts; a licence that ended by the hub's own time has ended. A clock that jumps ahead while this
    /// program runs doesn't end one either (<see cref="SteadyNow"/>).
    /// </summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <param name="nowUtc">The time now, by this computer's clock.</param>
    /// <returns>The day.</returns>
    public static DateOnly LicenceDay(string? licenceFile, DateTime nowUtc)
    {
        nowUtc = SteadyNow(nowUtc);
        if (StoredRecordOf(licenceFile) is not { } record)
        {
            return DateOnly.FromDateTime(nowUtc);
        }

        var hub = record.LastHubUtc.UtcDateTime;
        var day = nowUtc > hub ? nowUtc : hub;
        if (record.LastLocalUtc?.UtcDateTime is { } local && nowUtc >= local)
        {
            var corrected = hub + (nowUtc - local);
            day = corrected < day ? corrected : day;
        }

        return DateOnly.FromDateTime(day);
    }

    /// <summary>
    /// Since when this folder uses its plan on a computer with another id: after a reinstalled system the plan is bound to an id
    /// that is gone. Only a folder in which the hub confirmed this plan before counts; the plan's file alone doesn't.
    /// </summary>
    /// <param name="licenceFile">The licence file's text; its signature was verified and it is bound to another computer id.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The first use on this computer, or <c>null</c> when the plan was never confirmed in this folder.</returns>
    public static DateTime? NewComputerSince(string? licenceFile, DateTime nowUtc)
    {
        if (LicenceIdOf(licenceFile)?.Trim() is not { Length: > 0 } id)
        {
            return null;
        }

        var (state, machine) = (ReadState(), CurrentMachine);
        MoveOwnNoteWithTheClock(id, machine, nowUtc);
        var (inState, inStore, inMemory) = FirstUsesNoted(state, id, machine, nowUtc);

        // This computer's own notes were only made for a folder with a confirmation: they stand for it when the state file is lost.
        if (ConfirmedHubUtcOf(state, id) is null && !IsNotedInState(state, id, machine) && inStore is null && inMemory is null)
        {
            return null;
        }

        var isFirstNote = inState is null && inStore is null && inMemory is null;
        var since = new[] { inState, inStore, inMemory }.Min() ?? nowUtc;
        var isTriedLately = inMemory is not null && RunTick - _newComputerUse!.NotedTick < NewComputerNoteInterval.TotalMilliseconds;
        if ((inState is not null && inStore is not null) || isTriedLately)
        {
            return since;
        }

        // Also kept in memory: where neither place can be written, the days still count.
        var own = OwnNote(id, machine);
        var (firstTick, misnoted) = (isFirstNote ? RunTick : own?.FirstTick, isFirstNote ? null : own?.MisnotedUtc);
        var notBefore = NotBefore(state, id, machine);
        if (inStore is null
            && LicenceHighWaterStore.NoteNewComputer(id, machine, AsUtc(since), notBefore is { } day ? AsUtc(day) : null, StateFolderKey, misnoted is { } wrong ? AsUtc(wrong) : null) is { } stored
            && stored.UtcDateTime < since)
        {
            // Another realm of the folder was first.
            (since, firstTick) = (stored.UtcDateTime, null);
        }

        _newComputerUse = new(id, machine, StateFile, since, RunTick, firstTick, misnoted);
        if (inState is null)
        {
            try
            {
                ChangeState(s => (s.NewComputerLicenceId, s.NewComputerMachine, s.NewComputerSinceUtc) = (id, machine, since));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A save folder that can't be written now must not stop a login; a later check notes it.
            }
        }

        return since;
    }

    /// <summary>Like <see cref="NewComputerSince"/>, but only reads what was noted.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The first use on this computer, or <c>null</c> when nothing was noted.</returns>
    public static DateTime? NewComputerNoted(string? licenceFile, DateTime nowUtc) => NewComputerNoted(licenceFile, nowUtc, ReadState());

    /// <summary>Whether the hub confirmed the plan for this computer; a licence file still bound to the former id is then as good as a new one.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <returns><c>true</c>, if so.</returns>
    public static bool IsComputerConfirmed(string? licenceFile)
        => LicenceIdOf(licenceFile)?.Trim() is { Length: > 0 } id
            && ((ReadState() is var state && ConfirmedHubUtcOf(state, id) is not null && string.Equals(state.PlanConfirmedMachine, CurrentMachine, StringComparison.OrdinalIgnoreCase))
                || StoredRecordOf(licenceFile) is { ConfirmedHubUtc: not null });

    /// <summary>Since when the plan is used on this computer without the host having confirmed the computer on the hub.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The first use, or <c>null</c> when there is nothing to confirm.</returns>
    public static DateTime? ComputerToConfirmSince(string? licenceFile, DateTime nowUtc)
        => LicenceMachineOf(licenceFile) is not null && !IsBoundTo(licenceFile, CurrentMachine) && !IsBoundTo(licenceFile, LegacyMachineId) && !IsComputerConfirmed(licenceFile)
            ? NewComputerNoted(licenceFile, nowUtc)
            : null;

    /// <summary>Forgets when this program started; for tests.</summary>
    internal static void ResetHubContact()
    {
        lock (ClockLock)
        {
            (_hubContactBegan, _steadyClock, _clockAheadSince, _tickOffsetForTests) = (null, null, null, 0);
        }
    }

    /// <summary>Lets this program run for longer without waiting; for tests.</summary>
    /// <param name="time">The time it ran.</param>
    internal static void RunOnForTests(TimeSpan time) => _tickOffsetForTests += (long)time.TotalMilliseconds;

    /// <summary>Forgets the first use on this computer kept in memory, like a restart; for tests.</summary>
    internal static void ResetNewComputerUse() => _newComputerUse = null;

    /// <summary>Counts while the computer runs, whatever its clock says.</summary>
    private static long RunTick => Environment.TickCount64 + _tickOffsetForTests;

    private static string CurrentMachine => MachineId.Length > 0 ? MachineId : HostMachineIdentity.MachineId;

    /// <summary>This folder in the computer's records: no path, only whether it is the same one.</summary>
    private static string? StateFolderKey
        => StateFile is { } file && Path.GetDirectoryName(Path.GetFullPath(file)) is { } saveDir ? FolderIdentity.CodeOf(FolderIdentity.FolderOf(saveDir)) : null;

    private static DateTimeOffset AsUtc(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    private static DateTime? ConfirmedHubUtcOf(DeveloperHubState state, string id)
        => string.Equals(state.HeartbeatLicenceId, id, StringComparison.Ordinal) ? state.PlanConfirmedHubUtc : null;

    /// <summary>A first use here can't be earlier than the hub's last confirmation for the former computer: such a note was made with a wrong clock.</summary>
    private static DateTime? NotBefore(DeveloperHubState state, string id, string machine)
        => string.Equals(state.PlanConfirmedMachine, machine, StringComparison.OrdinalIgnoreCase) ? null : ConfirmedHubUtcOf(state, id);

    private static bool IsNotedInState(DeveloperHubState state, string id, string machine)
        => state.NewComputerSinceUtc is not null
            && string.Equals(state.NewComputerLicenceId, id, StringComparison.Ordinal)
            && string.Equals(state.NewComputerMachine, machine, StringComparison.OrdinalIgnoreCase);

    private static DateTime? NewComputerNoted(string? licenceFile, DateTime nowUtc, DeveloperHubState state)
    {
        if (LicenceIdOf(licenceFile)?.Trim() is not { Length: > 0 } id)
        {
            return null;
        }

        var (inState, inStore, inMemory) = FirstUsesNoted(state, id, CurrentMachine, nowUtc);
        return new[] { inState, inStore, inMemory }.Min();
    }

    private static NewComputerUse? OwnNote(string id, string machine)
        => _newComputerUse is { } use && use.Id == id && use.Machine == machine && use.StateFile == StateFile ? use : null;

    /// <summary>
    /// How long ago this run noted the first use is known without the clock. When the clock was changed since, the note moves with it,
    /// in every place it was written to.
    /// </summary>
    private static void MoveOwnNoteWithTheClock(string id, string machine, DateTime nowUtc)
    {
        if (_hubContactBegan is not null
            && OwnNote(id, machine) is { FirstTick: { } firstTick } own
            && nowUtc.AddMilliseconds(firstTick - RunTick) is var since
            && (since - own.SinceUtc).Duration() > ClockTolerance)
        {
            _newComputerUse = own with { SinceUtc = since, MisnotedUtc = own.SinceUtc, NotedTick = RunTick - (long)NewComputerNoteInterval.TotalMilliseconds };
        }
    }

    /// <summary>The first use on this computer as the save folder, the computer and this run know it; only usable notes.</summary>
    private static (DateTime? InState, DateTime? InStore, DateTime? InMemory) FirstUsesNoted(DeveloperHubState state, string id, string machine, DateTime nowUtc)
    {
        var notBefore = NotBefore(state, id, machine);
        var isConfirmedInFolder = ConfirmedHubUtcOf(state, id) is not null || IsNotedInState(state, id, machine);
        var record = LicenceHighWaterStore.ReadCached(id, machine).Record;
        var use = OwnNote(id, machine);
        var isRecordUsable = isConfirmedInFolder || (record?.NewComputerFolder is { } folder && folder == StateFolderKey);
        var inState = IsNotedInState(state, id, machine) ? Usable(state.NewComputerSinceUtc) : null;
        var inStore = isRecordUsable ? Usable(record?.NewComputerSinceUtc?.UtcDateTime) : null;

        // What another realm noted is only remembered for when it can't be read any more: that realm may have put it right.
        var isRemembered = use is not null && (use.FirstTick is not null || (inState is null && inStore is null));
        return (inState, inStore, isRemembered ? Usable(use!.SinceUtc) : null);

        DateTime? Usable(DateTime? since) => since <= nowUtc && !(since < notBefore && nowUtc >= notBefore) && since != use?.MisnotedUtc ? since : null;
    }

    private static LicenceHighWaterStore.LicenceHighWaterRecord? StoredRecordOf(string? licenceFile)
        => LicenceIdOf(licenceFile)?.Trim() is { Length: > 0 } id ? LicenceHighWaterStore.ReadCached(id, CurrentMachine).Record : null;

    private static bool IsFirstTryPending()
        => Url.Length > 0
            && _hubContactBegan is { } began
            && RunTick - began.Tick < FirstTryWait.TotalMilliseconds
            && (ReadState().LastHubFailedUtc is not { } failed || failed < began.Utc);

    /// <summary>
    /// Notes a failed try. The days start again after a long time without any try (the computer was off, the file is from a backup or
    /// from an earlier version) and when the first one lies in the future (noted while the clock was wrong).
    /// </summary>
    private static void NoteHubUnreachable(DeveloperHubState state, DateTime nowUtc)
    {
        if (state.FirstHubUnreachableUtc is not { } first || first > nowUtc
            || state.LastHubFailedUtc is not { } last || nowUtc - last >= LicenceHighWaterStore.TryGap)
        {
            state.FirstHubUnreachableUtc = nowUtc;
        }

        state.LastHubFailedUtc = nowUtc;
    }

    private static DeveloperHubState NoteHubSwitchedOff(DeveloperHubState state, DateTime nowUtc)
    {
        if (Url.Length > 0 || state.FirstHubUnreachableUtc is not null)
        {
            return state;
        }

        try
        {
            return ChangeState(s => s.FirstHubUnreachableUtc ??= nowUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A save folder that can't be written now must not stop a login; the next check notes it.
            return state;
        }
    }

    /// <summary>A first use of a licence on this computer.</summary>
    /// <param name="Id">The licence.</param>
    /// <param name="Machine">The computer.</param>
    /// <param name="StateFile">The state file of the folder.</param>
    /// <param name="SinceUtc">The first use.</param>
    /// <param name="NotedTick">When it was last tried to write it down.</param>
    /// <param name="FirstTick">When it was, if this run noted it first.</param>
    /// <param name="MisnotedUtc">What this run wrote down before the clock was changed.</param>
    private sealed record NewComputerUse(string Id, string Machine, string? StateFile, DateTime SinceUtc, long NotedTick, long? FirstTick, DateTime? MisnotedUtc);
}
