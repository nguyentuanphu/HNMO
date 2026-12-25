// <copyright file="EntitlementAuthority.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Integrity;

using System.IO;
using System.Threading;
using HNMO.Security.Core;

/// <summary>
/// Asks the native security library for the limits of this server. The login, the connect server, the folder count and the
/// regular check each ask for themselves; what they worked out in the program is compared with the answer, and the stricter
/// one counts. The server always runs: when the library which came with the release is gone, it is the free server until
/// the library is back.
/// </summary>
public static class EntitlementAuthority
{
    private static readonly Lock Sync = new();
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RoutineCheckInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LibraryInterval = TimeSpan.FromSeconds(10);
    private static SecurityIntegrityStatus? _package;
    private static long _nextPackageCheck;
    private static long _nextLibraryCheck;
    private static int _isChecking;

    /// <summary>
    /// Gets a value indicating whether this release brought the library for this system, but it isn't there or is one of
    /// an earlier release. Looked for again every ten seconds, so a repaired folder needs no restart.
    /// </summary>
    public static bool IsLibraryMissing
    {
        get
        {
            if (!(IsRequiredForTests ?? NativeRequirement.IsRequiredHere) || IntegrityVerifier.GetSecurityBridge().HasEntitlementRules)
            {
                return false;
            }

            return !(IsDue(ref _nextLibraryCheck, LibraryInterval) && IntegrityVerifier.TryFindNativeLibraryAgain());
        }
    }

    /// <summary>Gets or sets a value which replaces what the build says about the library (tests).</summary>
    internal static bool? IsRequiredForTests { get; set; }

    /// <summary>Gets a value indicating whether a test answers with keys of its own.</summary>
    public static bool IsAnsweredByTests => AnswerForTests is not null;

    /// <summary>Gets or sets the library's part with other keys (tests).</summary>
    internal static Func<EntitlementQuery, EntitlementAnswer>? AnswerForTests { get; set; }

    /// <summary>Works out the limits.</summary>
    /// <param name="query">What the program knows.</param>
    /// <returns>The limits and the reason.</returns>
    public static EntitlementAnswer Evaluate(EntitlementQuery query)
        => Decide(query, static (bridge, complete) => bridge.Evaluate(complete));

    /// <summary>Decides whether one more player may enter.</summary>
    /// <param name="query">What the program knows.</param>
    /// <param name="othersInGame">The players who are in the game already.</param>
    /// <returns>Whether there is a place.</returns>
    public static bool Admits(EntitlementQuery query, int othersInGame)
    {
        var isAdmitted = false;
        var limits = Decide(query, (bridge, complete) =>
        {
            if (bridge.Admit(complete, othersInGame) is not { } decision)
            {
                return null;
            }

            isAdmitted = decision.IsAdmitted;
            return decision.Limits;
        });
        return isAdmitted || (othersInGame >= 0 && othersInGame < limits.MaximumPlayers);
    }

    /// <summary>Checks the hub's signed list of withdrawn licences.</summary>
    /// <param name="document">The signed document.</param>
    /// <returns>Its payload; <c>null</c> when it isn't genuine.</returns>
    public static byte[]? OpenWithdrawalList(ReadOnlySpan<byte> document) => IntegrityVerifier.GetSecurityBridge().OpenWithdrawalList(document);

    /// <summary>Forgets the last results (tests).</summary>
    internal static void Reset()
    {
        lock (Sync)
        {
            _package = null;
        }

        IsRequiredForTests = null;
        AnswerForTests = null;
        Volatile.Write(ref _nextPackageCheck, 0);
        Volatile.Write(ref _nextLibraryCheck, 0);
    }

    private static EntitlementAnswer Decide(EntitlementQuery query, Func<NativeSecurityBridge, EntitlementQuery, EntitlementAnswer?> ask)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (IsLibraryMissing)
        {
            return EntitlementAnswer.Free(EntitlementReason.LibraryMissing, EntitlementRules.Evaluate(query).HasPaidPlan);
        }

        if (AnswerForTests is { } answer)
        {
            return answer(query);
        }

        var complete = query with { Package = Stricter(query.Package, OwnPackageCheck()) };

        // No answer: the library couldn't read the question. In doubt the same rules in this program decide.
        return ask(IntegrityVerifier.GetSecurityBridge(), complete) ?? EntitlementRules.Evaluate(complete);
    }

    // The library reads the program files itself, beside the login: nobody waits for it. Until its first result, and while a
    // file is held by another program, the last known result counts.
    private static SecurityIntegrityStatus? OwnPackageCheck()
    {
        if (IntegrityVerifier.IsPackagedBuild
            && IntegrityVerifier.GetSecurityBridge().HasEntitlementRules
            && IsDue(ref _nextPackageCheck, CheckInterval)
            && Interlocked.Exchange(ref _isChecking, 1) == 0)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    var serverFolder = AppContext.BaseDirectory;
                    if (IntegrityVerifier.GetSecurityBridge().CheckPackage(serverFolder, Path.GetFullPath(Path.Combine(serverFolder, ".."))) is { } result)
                    {
                        lock (Sync)
                        {
                            _package = result;
                        }

                        // The program looks every minute too; what needs a second look soon is a folder being repaired.
                        if (result is SecurityIntegrityStatus.Ok or SecurityIntegrityStatus.Unsigned)
                        {
                            Volatile.Write(ref _nextPackageCheck, Environment.TickCount64 + (long)RoutineCheckInterval.TotalMilliseconds);
                        }
                    }
                }
                finally
                {
                    Volatile.Write(ref _isChecking, 0);
                }
            });
        }

        lock (Sync)
        {
            return _package;
        }
    }

    private static SecurityIntegrityStatus Stricter(SecurityIntegrityStatus known, SecurityIntegrityStatus? own)
        => own is not { } result || known is not (SecurityIntegrityStatus.Ok or SecurityIntegrityStatus.Unsigned) ? known : result;

    private static bool IsDue(ref long next, TimeSpan interval)
    {
        var now = Environment.TickCount64;
        var planned = Volatile.Read(ref next);
        return now >= planned && Interlocked.CompareExchange(ref next, now + (long)interval.TotalMilliseconds, planned) == planned;
    }
}
