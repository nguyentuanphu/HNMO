// <copyright file="AccountSafetyState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AccountSafety;

/// <summary>Persisted item lock and PIN lockout state per account.</summary>
public sealed class AccountSafetyState
{
    /// <summary>Gets or sets per-account safety records keyed by login name.</summary>
    public Dictionary<string, AccountRecord> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public sealed class AccountRecord
    {
        public int WrongTries { get; set; }

        public DateTime? LockedOutUntilUtc { get; set; }

        public List<LockedItemEntry> LockedItems { get; set; } = [];
    }

    public sealed class LockedItemEntry
    {
        public string Storage { get; set; } = "inventory";

        public byte Slot { get; set; }

        public Guid? ItemId { get; set; }

        public Guid? Serial { get; set; }

        public string Name { get; set; } = string.Empty;

        public DateTime? UnlockAtUtc { get; set; }
    }
}
