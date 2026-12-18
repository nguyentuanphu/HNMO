// <copyright file="HostHubLinkStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// Safe offline-verified summary of the current folder's link to an HNMO Hub account.
/// Never includes secret credentials or account tokens.
/// </summary>
/// <param name="IsLinked">Whether a valid, machine/folder-matching signed receipt is present.</param>
/// <param name="MaskedEmail">Masked account email when linked; otherwise <see langword="null"/>.</param>
/// <param name="AccountId">Hub account ID when linked; otherwise <see langword="null"/>.</param>
/// <param name="AuthMethods">Verified authentication methods (e.g., <c>google</c>).</param>
/// <param name="LinkedAtUtc">UTC time the receipt was linked/issued, if linked.</param>
/// <param name="Reason">Short machine-readable or diagnostic verification status reason.</param>
/// <param name="FolderMismatchWarning">Whether the machine matches cleanly while the folder code differs (soft warning; triggers silent refresh when online).</param>
/// <param name="AuthMethod">Receipt issuing authentication method (<c>google-relay</c> or <c>account</c>), if known.</param>
/// <param name="Purpose">Receipt purpose claim (<c>admin</c> or <c>account</c>), if known.</param>
public sealed record HostHubLinkStatus(
    bool IsLinked,
    string? MaskedEmail,
    string? AccountId,
    IReadOnlyList<string> AuthMethods,
    DateTimeOffset? LinkedAtUtc,
    string Reason,
    bool FolderMismatchWarning = false,
    string? AuthMethod = null,
    string? Purpose = null);
