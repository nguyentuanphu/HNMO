// <copyright file="DeveloperHub.HostRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>The functions of a host without a linked account: when their notice time began, and the rules in force.</summary>
public static partial class DeveloperHub
{
    /// <summary>
    /// Notes the first start with these rules. A server which was in use before keeps everything for
    /// <see cref="HostFeatureRules.NoticeDays"/> days from then; a new one has no notice time. The date is kept a second time
    /// outside of the save folder, so a lost or removed state file doesn't start the days again.
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="wasInUse">Whether the server was in use before this start.</param>
    public static void NoteHostRulesStart(DateTimeOffset nowUtc, bool wasInUse)
    {
        if (ReadState().HostRulesNoticeStartedUtc is not null)
        {
            return;
        }

        DateTimeOffset started;
        if (string.IsNullOrEmpty(FolderCode))
        {
            started = wasInUse ? nowUtc : nowUtc.AddDays(-HostFeatureRules.NoticeDays);
            ChangeState(s => s.HostRulesNoticeStartedUtc ??= started.UtcDateTime);
            return;
        }

        var id = HostRulesRecordId();
        var machine = MachineId.Length > 0 ? MachineId : PlayerLicense.MachineId;
        if (LicenceHighWaterStore.Read(id, machine) is { IsValid: true, Record: { } record })
        {
            started = record.LastHubUtc < nowUtc ? record.LastHubUtc : nowUtc;
        }
        else
        {
            started = wasInUse ? nowUtc : nowUtc.AddDays(-HostFeatureRules.NoticeDays);
            LicenceHighWaterStore.TryAdvance(id, machine, started);
        }

        ChangeState(s => s.HostRulesNoticeStartedUtc ??= started.UtcDateTime);
    }

    /// <summary>Gets when the notice time of a host without a linked account ends.</summary>
    /// <returns>The time; <c>null</c> before <see cref="NoteHostRulesStart"/>.</returns>
    public static DateTimeOffset? HostRulesNoticeEndsUtc()
        => ReadState().HostRulesNoticeStartedUtc is { } started
            ? new DateTimeOffset(DateTime.SpecifyKind(started, DateTimeKind.Utc)).AddDays(HostFeatureRules.NoticeDays)
            : null;

    /// <summary>Works out the functions of this host.</summary>
    /// <param name="nowUtc">The time.</param>
    /// <returns>The rules.</returns>
    public static HostFeatureRules EvaluateHostRules(DateTimeOffset nowUtc)
        => SignedHostSwitches.ToRules(
            IsHostLinkedToHub(nowUtc: nowUtc).IsLinked,
            HostRulesNoticeEndsUtc(),
            nowUtc,
            SignedHostSwitches.Read(ReadState().FeaturePolicy, MachineId, LegacyMachineId, Volatile.Read(ref _testFeaturePolicyPublicKeyPem)));

    private static string HostRulesRecordId()
        => "host-rules-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(FolderCode)))[..16];
}
