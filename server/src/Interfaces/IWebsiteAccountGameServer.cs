// <copyright file="IWebsiteAccountGameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Collections.Generic;
using System.Threading;

/// <summary>Composite live character state payload including bag artwork grid and VIP level.</summary>
/// <param name="State">Character session state and Zen runway metrics.</param>
/// <param name="Bag">8x8 inventory bag snapshot with rendering metadata.</param>
/// <param name="IsAlive">Whether the character is currently alive.</param>
/// <param name="VipLevel">Account VIP tier level.</param>
public sealed record LiveCharacterStateReply(
    LiveCharacterState State,
    LiveBagSnapshot Bag,
    bool IsAlive,
    int VipLevel);

/// <summary>Internal account-page operations. The website API must authenticate and stamp the subject itself.</summary>
public interface IWebsiteAccountGameServer
{
    /// <summary>Reads owned mission/calendar/referral state without mutating gameplay state.</summary>
    /// <param name="subject">The verified account and character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current authoritative board or availability status.</returns>
    ValueTask<WebsiteMissionsReply> ReadWebsiteMissionsAsync(WebsiteMissionSubject subject, CancellationToken cancellationToken);

    /// <summary>Invokes existing mission actions for the verified live character under its persistence lock.</summary>
    /// <param name="subject">The verified account and character.</param>
    /// <param name="action">Mission, streak, calendar or invite.</param>
    /// <param name="argument">The mission identifier or invitation code, where required.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result and refreshed board.</returns>
    ValueTask<WebsiteMissionsReply> ClaimWebsiteMissionsAsync(WebsiteMissionSubject subject, string action, string argument, CancellationToken cancellationToken);

    /// <summary>Reads live state and 8x8 bag artwork snapshot for an online or offline character owned by <paramref name="loginName"/>.</summary>
    /// <param name="loginName">Authenticated account login name.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="realmKey">Owning realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The live state reply, or <see langword="null"/> if not found on this server.</returns>
    ValueTask<LiveCharacterStateReply?> GetLiveCharacterStateAsync(string loginName, string characterName, string realmKey, CancellationToken cancellationToken)
        => ValueTask.FromResult<LiveCharacterStateReply?>(null);

    /// <summary>Reads the 2D mini-map snapshot around an owned character (strictly excluding invisible GMs).</summary>
    /// <param name="loginName">Authenticated account login name.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The mini-map snapshot, or <see langword="null"/> if not found on this server.</returns>
    ValueTask<LiveMinimapSnapshot?> GetLiveMinimapAsync(string loginName, string characterName, CancellationToken cancellationToken)
        => ValueTask.FromResult<LiveMinimapSnapshot?>(null);

    /// <summary>Reads recent bounded loot entries for an owned offline character.</summary>
    /// <param name="loginName">Authenticated account login name.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="filter">Filter (<c>all</c>, <c>rare</c>, <c>excellent</c>, <c>ancient</c>, or <c>jewels</c>).</param>
    /// <param name="limit">Maximum number of entries to return (1–200).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Newest-first loot entries, or <see langword="null"/> if not found on this server.</returns>
    ValueTask<IReadOnlyList<LiveLootEntry>?> GetLiveLootAsync(string loginName, string characterName, string filter, int limit, CancellationToken cancellationToken)
        => ValueTask.FromResult<IReadOnlyList<LiveLootEntry>?>(null);

    /// <summary>
    /// Gets the loot and alerts of an owned character which a reader doesn't know yet.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="sessionId">The session the reader knows, or <see langword="null"/>.</param>
    /// <param name="lootAfter">The newest loot sequence number the reader knows.</param>
    /// <param name="alertsAfter">The newest alert sequence number the reader knows.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The news, or <see langword="null"/> when the character isn't on this server.</returns>
    ValueTask<LiveCharacterNews?> GetLiveNewsAsync(string loginName, string characterName, string? sessionId, long lootAfter, long alertsAfter, CancellationToken cancellationToken)
        => ValueTask.FromResult<LiveCharacterNews?>(null);

    /// <summary>
    /// Gets the public key with which a browser subscribes to this server's push messages.
    /// </summary>
    /// <returns>The key, or <see langword="null"/>.</returns>
    string? GetLivePushPublicKey() => null;

    /// <summary>
    /// Checks whether a spectator stream could open without consuming a slot.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="realmKey">The key of the season.</param>
    /// <returns><see langword="null"/> when allowed; otherwise a machine-readable error code.</returns>
    string? CheckLiveSpectatorCapacity(string loginName, string characterName, string realmKey) => null;

    /// <summary>
    /// Starts a read-only 3D view of an owned character.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="realmKey">The key of the season.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The view or the reason why it was refused.</returns>
    ValueTask<LiveSpectatorOpenResult> OpenLiveSpectatorAsync(string loginName, string characterName, string realmKey, CancellationToken cancellationToken)
        => ValueTask.FromResult(new LiveSpectatorOpenResult(null, LiveErrorCodes.CharacterNotFound));

    /// <summary>Executes a safe offline control action on an owned character (online real players return <c>409 not_offlevel</c>).</summary>
    /// <param name="loginName">Authenticated account login name.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="request">The control request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The control outcome.</returns>
    ValueTask<LiveControlResult> ExecuteLiveControlAsync(string loginName, string characterName, LiveControlRequest request, CancellationToken cancellationToken)
        => ValueTask.FromResult(new LiveControlResult(false, 404, LiveErrorCodes.CharacterNotFound, false, false, "Character not found."));
}
