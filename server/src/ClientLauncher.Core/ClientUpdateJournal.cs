// <copyright file="ClientUpdateJournal.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;

/// <summary>
/// Atomic persisted state for an in-progress client update or repair transaction.
/// </summary>
public sealed record ClientUpdateJournal(
    int SchemaVersion,
    string TransactionId,
    string ClientDirectory,
    string JobDirectory,
    string BackupDirectory,
    string VersionBackupDirectory,
    string? PreviousVersion,
    string TargetVersion,
    string? ManifestGenerationId,
    ClientUpdateState State,
    IReadOnlyList<ClientUpdateJournalFile> Files,
    IReadOnlyList<ClientVersionBackupEntry> VersionBackups,
    string? RelaunchServerKey,
    string? RelaunchSeason,
    int? RunnerPid,
    string? LastError,
    DateTimeOffset UpdatedUtc,
    long? RunnerStartTimeUtcTicks = null);
