// <copyright file="InterruptedRestoreNoticeKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The kind of a notice about an interrupted restore.</summary>
public enum InterruptedRestoreNoticeKind
{
    /// <summary>A live database refused connections after an interrupted restore, and connections were allowed again.</summary>
    ConnectionsEnabledAgain,

    /// <summary>The old database was moved away during an interrupted restore, and was taken back.</summary>
    OldDatabaseRecovered,

    /// <summary>A copy which a restore has left is still present in PostgreSQL.</summary>
    LeftoverCopy,
}
