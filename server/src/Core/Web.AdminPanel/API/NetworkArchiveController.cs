// <copyright file="NetworkArchiveController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Downloads recorded network packet capture archives (§3, §6).</summary>
[ApiController]
[Route("api/network-archive")]
[Authorize(Policy = AdminPolicies.Administrator)]
public sealed partial class NetworkArchiveController(NetworkArchiveController.IPacketArchive? archive = null) : ControllerBase
{
    /// <summary>Abstraction for packet archive retrieval.</summary>
    public interface IPacketArchive
    {
        /// <summary>Opens a recorded capture session by <paramref name="sessionId"/>.</summary>
        /// <param name="sessionId">The session identifier.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The session metadata and parts, or <c>null</c> if not found.</returns>
        Task<ArchivedSession?> GetSessionAsync(string sessionId, CancellationToken cancellationToken);
    }

    /// <summary>Downloads a capture session as CSV (<c>.mucap</c>).</summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The CSV stream or 404.</returns>
    [HttpGet("{**sessionId}")]
    public async Task<IActionResult> DownloadAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return this.BadRequest();
        }

        if (archive is null)
        {
            return this.NotFound();
        }

        var session = await archive.GetSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return this.NotFound();
        }

        var sb = new StringBuilder();
        sb.Append(session.StartTimestamp.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
        foreach (var partLines in session.PartFiles)
        {
            var first = true;
            foreach (var line in partLines)
            {
                if (first)
                {
                    first = false;
                    continue;
                }

                sb.Append(line).Append('\n');
            }
        }

        var sanitizedAccount = SanitizeAccountName(session.AccountName);
        var fileName = $"{sanitizedAccount}_{session.StartTimestamp.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}.mucap";
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return this.File(bytes, "text/csv", fileName);
    }

    /// <summary>Sanitizes an account name to <c>[A-Za-z0-9_-]</c> with fallback <c>"session"</c> (§3).</summary>
    /// <param name="accountName">The raw account name.</param>
    /// <returns>The sanitized file name stem.</returns>
    internal static string SanitizeAccountName(string? accountName)
    {
        if (string.IsNullOrWhiteSpace(accountName))
        {
            return "session";
        }

        var cleaned = InvalidFilenameChars().Replace(accountName, string.Empty);
        return string.IsNullOrEmpty(cleaned) ? "session" : cleaned;
    }

    [GeneratedRegex("[^A-Za-z0-9_-]", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidFilenameChars();

    /// <summary>Archived network capture session.</summary>
    /// <param name="AccountName">The account name.</param>
    /// <param name="StartTimestamp">The session start timestamp.</param>
    /// <param name="PartFiles">The lines of each part file.</param>
    public sealed record ArchivedSession(string? AccountName, DateTimeOffset StartTimestamp, IReadOnlyList<IReadOnlyList<string>> PartFiles);
}
