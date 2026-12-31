// <copyright file="SharedCoinRecoverySnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

/// <summary>Snapshot of the most recent shared-coin recovery pass reported by a realm.</summary>
/// <param name="RealmId">The realm identifier that ran recovery.</param>
/// <param name="FoundCount">Number of open prepared transactions belonging to this realm.</param>
/// <param name="OtherRealmFoundCount">Number of open prepared transactions belonging to other realms detected and left untouched.</param>
/// <param name="IndeterminateCount">Number of prepared transactions left unsettled after the pass.</param>
/// <param name="RecordedAtUtc">UTC timestamp when the snapshot was recorded.</param>
public sealed record SharedCoinRecoverySnapshot(
    string RealmId,
    int FoundCount,
    int OtherRealmFoundCount,
    int IndeterminateCount,
    DateTime RecordedAtUtc);
