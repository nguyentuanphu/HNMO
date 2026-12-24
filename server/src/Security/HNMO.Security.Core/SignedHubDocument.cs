// <copyright file="SignedHubDocument.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

using System.Text.Json;

/// <summary>
/// A small document signed by the hub: <c>{ "payload": "&lt;base64 JSON&gt;", "signature": "&lt;base64&gt;" }</c>. The signature covers the
/// kind's own first line and the payload, so a document of one kind is never taken for another.
/// </summary>
public static class SignedHubDocument
{
    /// <summary>The largest document that is read.</summary>
    public const int MaximumBytes = 4 * 1024 * 1024;

    /// <summary>Gets the first line of the list of withdrawn licences.</summary>
    public static ReadOnlySpan<byte> WithdrawnLicences => "HNMO-LICENCE-WITHDRAWN-V1\n"u8;

    /// <summary>Gets the first line of the note about a download.</summary>
    public static ReadOnlySpan<byte> DownloadNote => "HNMO-DOWNLOAD-MARK-V1\n"u8;

    /// <summary>Checks a document and gives its payload.</summary>
    /// <param name="document">The document.</param>
    /// <param name="kind">The first line of its kind.</param>
    /// <param name="keys">The keys it may be signed with.</param>
    /// <returns>The payload; <c>null</c> when the document is unreadable or not genuine.</returns>
    public static byte[]? Open(ReadOnlySpan<byte> document, ReadOnlySpan<byte> kind, IReadOnlyList<byte[]> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (document.IsEmpty || document.Length > MaximumBytes || !SecurityLicenseParser.TryParseEnvelope(document, out var payload, out var signature))
        {
            return null;
        }

        foreach (var key in keys)
        {
            if (Ed25519Verifier.VerifyDomainSeparatedPem(kind, payload, signature, key))
            {
                return payload;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the list of withdrawn licences: <c>{ "v": 1, "revision": 7, "issued": "…", "withdrawn": ["&lt;licence id&gt;", …] }</c>. A
    /// newer list may leave an id out again: that licence is in force again.
    /// </summary>
    /// <param name="document">The signed document.</param>
    /// <param name="keys">The keys it may be signed with.</param>
    /// <param name="revision">The list's number; a higher one is newer.</param>
    /// <param name="licenceIds">The ids of the withdrawn licences.</param>
    /// <returns>Whether the list is genuine and readable.</returns>
    public static bool TryReadWithdrawals(ReadOnlySpan<byte> document, IReadOnlyList<byte[]> keys, out long revision, out IReadOnlySet<string> licenceIds)
    {
        revision = 0;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        licenceIds = ids;
        if (Open(document, WithdrawnLicences, keys) is not { } payload)
        {
            return false;
        }

        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("v"u8, out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1
                || !root.TryGetProperty("revision"u8, out var rev) || rev.ValueKind != JsonValueKind.Number || !rev.TryGetInt64(out var value) || value < 1
                || !root.TryGetProperty("withdrawn"u8, out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var id in list.EnumerateArray())
            {
                if (id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } text)
                {
                    ids.Add(text);
                }
            }

            revision = value;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
