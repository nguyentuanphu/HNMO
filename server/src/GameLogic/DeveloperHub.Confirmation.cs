// <copyright file="DeveloperHub.Confirmation.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using HNMO.Interfaces;

/// <summary>
/// Since when a paid plan couldn't be confirmed by the hub. When in doubt a paying host keeps the plan: a computer that was
/// switched off, a restored backup, a wrong clock or a file that can't be read never count as days offline.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>How long a program that just started waits for its own first try to reach the hub before older notes count.</summary>
    private static readonly TimeSpan FirstTryWait = TimeSpan.FromHours(2);

    private static (DateTime Utc, long Tick)? _hubContactBegan;

    /// <summary>
    /// Says that this program just started: what an earlier run (or a restored backup) noted about the hub being out of reach
    /// counts again once a try of this run failed, too.
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    public static void BeginHubContact(DateTime nowUtc) => _hubContactBegan = (nowUtc, Environment.TickCount64);

    /// <summary>Since when the hub couldn't confirm the plan, by this computer's clock.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The first failed try since the last confirmation; <c>null</c> when nothing is overdue.</returns>
    public static DateTime? PlanUnconfirmedSince(string? licenceFile, DateTime nowUtc)
    {
        var state = NoteHubSwitchedOff(ReadState(), nowUtc);
        var noted = state.FirstHubUnreachableUtc is { } first && first <= nowUtc ? first : (DateTime?)null;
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
        if (since > nowUtc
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
    /// leaves the licence valid counts; a licence that ended by the hub's own time has ended.
    /// </summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <param name="nowUtc">The time now, by this computer's clock.</param>
    /// <returns>The day.</returns>
    public static DateOnly LicenceDay(string? licenceFile, DateTime nowUtc)
    {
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
        if (Url.Length == 0 || LicenceIdOf(licenceFile)?.Trim() is not { Length: > 0 } id)
        {
            return null;
        }

        var state = ReadState();
        if (state.LastHeartbeatHubUtc is null || !string.Equals(state.HeartbeatLicenceId, id, StringComparison.Ordinal))
        {
            return null;
        }

        var machine = CurrentMachine;
        var inState = string.Equals(state.NewComputerLicenceId, id, StringComparison.Ordinal)
            && string.Equals(state.NewComputerMachine, machine, StringComparison.OrdinalIgnoreCase)
            && state.NewComputerSinceUtc <= nowUtc
                ? state.NewComputerSinceUtc
                : null;
        var inStore = LicenceHighWaterStore.ReadCached(id, machine).Record?.NewComputerSinceUtc?.UtcDateTime;
        inStore = inStore <= nowUtc ? inStore : null;
        if (inState is not null)
        {
            return inStore < inState ? inStore : inState;
        }

        var since = inStore ?? nowUtc;
        if (inStore is null)
        {
            LicenceHighWaterStore.NoteNewComputer(id, machine, new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)));
        }

        try
        {
            ChangeState(s => (s.NewComputerLicenceId, s.NewComputerMachine, s.NewComputerSinceUtc) = (id, machine, since));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A save folder that can't be written now must not stop a login; the next check notes it.
        }

        return since;
    }

    /// <summary>Like <see cref="NewComputerSince"/>, but only reads what was noted.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <returns>The first use on this computer, or <c>null</c> when nothing was noted.</returns>
    public static DateTime? NewComputerNoted(string? licenceFile)
        => ReadState() is { NewComputerSinceUtc: { } since } state
            && string.Equals(state.NewComputerLicenceId, LicenceIdOf(licenceFile)?.Trim(), StringComparison.Ordinal)
            && string.Equals(state.NewComputerMachine, CurrentMachine, StringComparison.OrdinalIgnoreCase)
                ? since
                : null;

    /// <summary>Forgets when this program started; for tests.</summary>
    internal static void ResetHubContact() => _hubContactBegan = null;

    private static string CurrentMachine => MachineId.Length > 0 ? MachineId : HostMachineIdentity.MachineId;

    private static LicenceHighWaterStore.LicenceHighWaterRecord? StoredRecordOf(string? licenceFile)
        => LicenceIdOf(licenceFile)?.Trim() is { Length: > 0 } id ? LicenceHighWaterStore.ReadCached(id, CurrentMachine).Record : null;

    private static bool IsFirstTryPending()
        => Url.Length > 0
            && _hubContactBegan is { } began
            && Environment.TickCount64 - began.Tick < FirstTryWait.TotalMilliseconds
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
}
