// <copyright file="ArchivedSessionDownload.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

using System.IO;
using System.Threading;

/// <summary>Makes one file of a session, for a download.</summary>
public static class ArchivedSessionDownload
{
    /// <summary>The type of the content.</summary>
    public const string ContentType = "text/csv";

    /// <summary>Gets the name of the file.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The name, which only has letters, digits, <c>-</c>, <c>_</c> and the ending.</returns>
    public static string GetFileName(ArchivedSessionInfo session)
    {
        var account = string.Concat(session.Metadata.AccountName.Select(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_' ? x : '_'));
        return $"{account}_{SessionFiles.GetTimeText(session.Metadata.StartTimestamp)}.mucap";
    }

    /// <summary>Writes the packets of all files of a session, with one header.</summary>
    /// <param name="session">The session.</param>
    /// <param name="target">Where it's written.</param>
    /// <param name="cancellationToken">The token to cancel.</param>
    /// <returns>A task.</returns>
    public static async Task WriteToAsync(ArchivedSessionInfo session, Stream target, CancellationToken cancellationToken = default)
    {
        var writer = new StreamWriter(target, leaveOpen: true);
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteLineAsync(SessionFiles.GetHeader(session.Metadata.StartTimestamp).AsMemory(), cancellationToken).ConfigureAwait(false);
            foreach (var part in session.Metadata.Parts)
            {
                using var reader = SessionFiles.OpenPart(session, part);
                if (reader is null)
                {
                    continue;
                }

                await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                {
                    await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
