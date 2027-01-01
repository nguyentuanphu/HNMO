// <copyright file="SetupSafetySummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Safety status summary displayed on the final wizard step.</summary>
/// <param name="HasBackup">Whether at least one backup exists.</param>
/// <param name="NewestBackupUtc">Timestamp of the newest backup, if any.</param>
/// <param name="AdminTwoFactorEnabled">Whether administrator two-factor authentication is enabled.</param>
public sealed record SetupSafetySummary(bool HasBackup, DateTimeOffset? NewestBackupUtc, bool AdminTwoFactorEnabled);
