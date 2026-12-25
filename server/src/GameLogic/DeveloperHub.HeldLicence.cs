// <copyright file="DeveloperHub.HeldLicence.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;

/// <summary>
/// The licence file is there, but another program (a backup or a virus scanner) holds it. The plan stays on from the last copy for
/// <see cref="LicenceHoldHours"/> hours, also over restarts; the copy passes the same checks as the file.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>The hours the plan stays on while the licence file can't be read.</summary>
    public const int LicenceHoldHours = 48;

    /// <summary>How long a failed try to write the start of the hours down isn't repeated.</summary>
    private const long HoldNoteIntervalMilliseconds = 60_000;

    /// <summary>The start of the hours while it can't be written down, so they still run out.</summary>
    private static UnsavedHold? _unsavedHold;

    /// <summary>Keeps a copy of a genuine licence that is in use. The hours of an unreadable file are over.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    public static void RememberLicence(string licenceFile)
    {
        var state = ReadState();
        if (state.LicenceUnreadableSinceUtc is not null || !string.Equals(state.LastLicenceFile, licenceFile, StringComparison.Ordinal))
        {
            TrySaveHold(s => (s.LastLicenceFile, s.LicenceUnreadableSinceUtc) = (licenceFile, null));
        }

        _unsavedHold = null;
    }

    /// <summary>Ends the hours of an unreadable licence file: it could be read, whatever it holds.</summary>
    public static void EndLicenceHold()
    {
        if (ReadState().LicenceUnreadableSinceUtc is not null)
        {
            TrySaveHold(s => s.LicenceUnreadableSinceUtc = null);
        }

        _unsavedHold = null;
    }

    /// <summary>
    /// Gets the copy that counts while the licence file can't be read, and until when. The hours begin with the first call, which
    /// every season of the folder shares.
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The copy and the end of its hours (UTC); <c>null</c> without a copy or after them.</returns>
    public static (string Licence, DateTime UntilUtc)? HeldLicence(DateTime nowUtc)
    {
        var state = ReadState();
        if (state.LastLicenceFile is not { Length: > 0 } copy)
        {
            return null;
        }

        var now = SteadyNow(nowUtc);
        var unsaved = _unsavedHold is { } hold && string.Equals(hold.StateFile, StateFile, StringComparison.Ordinal) ? hold : null;
        var since = state.LicenceUnreadableSinceUtc ?? unsaved?.SinceUtc;
        if (since is null || since > now + ClockTolerance)
        {
            // Not noted yet, or noted while the computer's clock was ahead.
            (since, unsaved) = (now, null);
        }

        if (state.LicenceUnreadableSinceUtc != since
            && (unsaved is null || Environment.TickCount64 - unsaved.TriedTick >= HoldNoteIntervalMilliseconds))
        {
            var start = since.Value;
            _unsavedHold = TrySaveHold(s => s.LicenceUnreadableSinceUtc = start) ? null : new(StateFile, start, Environment.TickCount64);
        }

        var until = since.Value.AddHours(LicenceHoldHours);
        return now < until ? (copy, until) : null;
    }

    private static bool TrySaveHold(Action<DeveloperHubState> change)
    {
        try
        {
            ChangeState(change);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A save folder that can't be written now must not stop a login or the start.
            return false;
        }
    }

    /// <summary>The start of the hours of an unreadable licence file which couldn't be written down.</summary>
    /// <param name="StateFile">The state file of the folder.</param>
    /// <param name="SinceUtc">The start.</param>
    /// <param name="TriedTick">When it was last tried to write it down.</param>
    private sealed record UnsavedHold(string? StateFile, DateTime SinceUtc, long TriedTick);
}
