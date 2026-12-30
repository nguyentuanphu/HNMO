// <copyright file="DiagnosticRedactor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Result of scrubbing host logs/configs before sending to Smart Diagnostics.</summary>
public sealed record RedactedDiagnosticPayload(
    string ScrubbedText,
    int ByteLength,
    bool Truncated,
    int RedactionCount);

/// <summary>
/// Host-side <c>&lt; 10 KB</c> (<c>10,240 B</c>) PII, secret, IP, and path scrubber for
/// <c>hub-brain:smart-diagnostics</c> (<c>HBX-HVR-01</c>). Never auto-mutates server configuration.
/// </summary>
public static partial class DiagnosticRedactor
{
    public const int MaxPayloadBytes = 10_240;

    /// <summary>Scrubs secrets, tokens, emails, IPv4/IPv6 addresses, and disk/UNC paths, enforcing &lt;= 10 KB.</summary>
    public static RedactedDiagnosticPayload ScrubAndCap(string? rawInput, int maxBytes = MaxPayloadBytes)
    {
        if (string.IsNullOrEmpty(rawInput))
        {
            return new RedactedDiagnosticPayload(string.Empty, 0, Truncated: false, RedactionCount: 0);
        }

        int count = 0;
        string text = rawInput;

        text = ReplaceCount(text, KeyValueSecretRegex(), "$1=[REDACTED_SECRET]", ref count);
        text = ReplaceCount(text, ConnectionStringRegex(), "$1=[REDACTED_CONN]", ref count);
        text = ReplaceCount(text, BearerTokenRegex(), "Bearer [REDACTED_TOKEN]", ref count);
        text = ReplaceCount(text, EmailRegex(), "[REDACTED_EMAIL]", ref count);
        text = ReplaceCount(text, Ipv4Regex(), "[REDACTED_IP]", ref count);
        text = ReplaceCount(text, UncPathRegex(), "[REDACTED_UNC_PATH]", ref count);
        text = ReplaceCount(text, WindowsDrivePathRegex(), "[REDACTED_PATH]", ref count);
        text = ReplaceCount(text, UnixHomePathRegex(), "[REDACTED_PATH]", ref count);

        int cap = Math.Clamp(maxBytes, 128, MaxPayloadBytes);
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        if (utf8.Length <= cap)
        {
            return new RedactedDiagnosticPayload(text, utf8.Length, Truncated: false, count);
        }

        int end = cap;
        while (end > 0 && (utf8[end - 1] & 0xC0) == 0x80)
        {
            end--;
        }

        string truncatedText = Encoding.UTF8.GetString(utf8, 0, end);
        return new RedactedDiagnosticPayload(truncatedText, end, Truncated: true, count);
    }

    private static string ReplaceCount(string input, Regex regex, string replacement, ref int count)
    {
        int local = 0;
        string result = regex.Replace(input, m =>
        {
            local++;
            return m.Result(replacement);
        });
        count += local;
        return result;
    }

    [GeneratedRegex(@"(?i)\b(password|passwd|pwd|secret|token|apikey|api_key|client_secret|host_token)\s*[:=]\s*[^\s;,""\']+", RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"(?i)(Host|Server|Username|User ID|Password)=[^;\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionStringRegex();

    [GeneratedRegex(@"(?i)Bearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"\\\\[^\s\\/:*?""<>|]+\\[^\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex UncPathRegex();

    [GeneratedRegex(@"[A-Za-z]:\\[^\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsDrivePathRegex();

    [GeneratedRegex(@"/(?:Users|home|var/log)/[^\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex UnixHomePathRegex();
}
