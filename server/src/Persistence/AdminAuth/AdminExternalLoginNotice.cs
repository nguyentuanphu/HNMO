// <copyright file="AdminExternalLoginNotice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

using System.Globalization;

/// <summary>
/// Helpers to format, mask, and parse external login notification payloads stored on <see cref="AdminUser.ExternalLoginNotice"/>.
/// </summary>
public static class AdminExternalLoginNotice
{
    /// <summary>Notification kind emitted when an administrator creates an external sign-in invite for a user.</summary>
    public const string InvitedKind = "invited";

    /// <summary>Notification kind emitted when an administrator unlinks an external sign-in binding or invite.</summary>
    public const string UnlinkedKind = "unlinked";

    /// <summary>Notification kind emitted when an external sign-in account is linked.</summary>
    public const string LinkedKind = "linked";

    /// <summary>Masks an email address for UI notices and audit logs without exposing the full local-part.</summary>
    /// <param name="email">Raw email address.</param>
    /// <returns>Masked representation (for example <c>a***@example.com</c>).</returns>
    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return string.Empty;
        }

        var trimmed = email.Trim();
        var at = trimmed.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at >= trimmed.Length - 1)
        {
            return "***";
        }

        var local = trimmed[..at];
        var domain = trimmed[(at + 1)..];
        var prefix = local.Length > 1 ? local[..1] : string.Empty;
        return $"{prefix}***@{domain}";
    }

    /// <summary>Formats a pipe-delimited security notice within the 512-character storage column limit.</summary>
    /// <param name="kind">Notice kind (<see cref="InvitedKind"/>, <see cref="UnlinkedKind"/>, or <see cref="LinkedKind"/>).</param>
    /// <param name="emailOrMasked">Target email address (automatically masked when unmasked).</param>
    /// <param name="actorLoginName">Acting administrator login name.</param>
    /// <param name="utcTimestamp">UTC timestamp of the event.</param>
    /// <returns>Serialized notice string.</returns>
    public static string Format(string kind, string? emailOrMasked, string? actorLoginName, DateTime utcTimestamp)
    {
        var safeKind = SanitizeField(string.IsNullOrWhiteSpace(kind) ? UnlinkedKind : kind, 24);
        var maskedEmail = SanitizeField(
            emailOrMasked is not null && emailOrMasked.Contains("***", StringComparison.Ordinal)
                ? emailOrMasked
                : MaskEmail(emailOrMasked),
            160);
        var safeActor = SanitizeField(string.IsNullOrWhiteSpace(actorLoginName) ? "admin" : actorLoginName, 100);
        var formatted = $"{safeKind}|{maskedEmail}|{safeActor}|{utcTimestamp.ToUniversalTime():O}";
        return formatted.Length <= 512 ? formatted : formatted[..512];
    }

    /// <summary>Parses a stored notice payload into its display components.</summary>
    /// <param name="rawNotice">Stored notice string.</param>
    /// <param name="kind">Parsed event kind.</param>
    /// <param name="maskedEmail">Parsed masked email address (if present).</param>
    /// <param name="actorLoginName">Parsed acting administrator login name.</param>
    /// <param name="timestampUtc">Parsed UTC timestamp (if present).</param>
    /// <returns><see langword="true"/> if valid notice data was parsed; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(
        string? rawNotice,
        out string kind,
        out string maskedEmail,
        out string actorLoginName,
        out DateTime? timestampUtc)
    {
        kind = string.Empty;
        maskedEmail = string.Empty;
        actorLoginName = "admin";
        timestampUtc = null;

        if (string.IsNullOrWhiteSpace(rawNotice))
        {
            return false;
        }

        var parts = rawNotice.Split('|');
        kind = parts[0].Trim();
        if (string.IsNullOrEmpty(kind))
        {
            return false;
        }

        if (parts.Length > 1)
        {
            maskedEmail = parts[1].Trim();
        }

        if (parts.Length > 2 && !string.IsNullOrWhiteSpace(parts[2]))
        {
            actorLoginName = parts[2].Trim();
        }

        if (parts.Length > 3
            && DateTime.TryParse(parts[3].Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedTime))
        {
            timestampUtc = parsedTime;
        }

        return true;
    }

    private static string SanitizeField(string value, int maxLength)
    {
        Span<char> buffer = stackalloc char[Math.Min(value.Length, maxLength)];
        var count = 0;
        foreach (var ch in value.Trim())
        {
            if (count >= buffer.Length)
            {
                break;
            }

            if (ch == '|' || char.IsControl(ch))
            {
                continue;
            }

            buffer[count++] = ch;
        }

        return new string(buffer[..count]);
    }
}
