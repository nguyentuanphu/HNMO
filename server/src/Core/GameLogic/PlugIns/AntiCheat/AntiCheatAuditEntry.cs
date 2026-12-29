// <copyright file="AntiCheatAuditEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>A single anti-cheat audit log entry.</summary>
public sealed class AntiCheatAuditEntry
{
    public DateTime AtUtc { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string Login { get; set; } = string.Empty;

    public string CharacterName { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;

    public string ActionTaken { get; set; } = "LoggedOnly";

    public string Detail { get; set; } = string.Empty;
}
