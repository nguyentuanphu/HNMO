// <copyright file="AccountLinkService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AccountLinking;

using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>Links accounts with the users of other services, by a code which a player gets in the game and enters there.</summary>
/// <remarks>Unconfirmed: a code is stored only as a hash, with the link; it takes the place of an older one. Who enters it gives up a link of another account.</remarks>
/// <param name="provider">Opens the stored data.</param>
/// <param name="configuration">The configuration of the game.</param>
/// <param name="clock">The clock.</param>
public class AccountLinkService(IPersistenceContextProvider provider, GameConfiguration configuration, IClock clock)
{
    /// <summary>The name of Discord as a service.</summary>
    public const string Discord = "discord";

    private const string Characters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private const int CodeLength = 8;

    /// <summary>Initializes a new instance of the <see cref="AccountLinkService"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    public AccountLinkService(IGameContext gameContext)
        : this(gameContext.PersistenceContextProvider, gameContext.Configuration, gameContext.Clock)
    {
    }

    /// <summary>Gets how long a code can be entered.</summary>
    public static TimeSpan CodeLifetime { get; } = TimeSpan.FromMinutes(10);

    /// <summary>Finds the link of an account.</summary>
    /// <param name="service">The name of the service.</param>
    /// <param name="accountId">The id of the account.</param>
    /// <returns>The link; <c>null</c> if there is none, or only a code which nobody has entered.</returns>
    public async ValueTask<AccountExternalLink?> FindAsync(string service, Guid accountId)
    {
        using var context = this.Open();
        return await FindAsync(context, service, accountId).ConfigureAwait(false) is { ExternalUserId: not null } link ? link : null;
    }

    /// <summary>Makes a code for an account.</summary>
    /// <param name="service">The name of the service.</param>
    /// <param name="accountId">The id of the account.</param>
    /// <param name="characterName">The name under which the user appears in the game.</param>
    /// <returns>The code.</returns>
    public async ValueTask<string> CreateCodeAsync(string service, Guid accountId, string characterName)
    {
        using var context = this.Open();
        var link = await FindAsync(context, service, accountId).ConfigureAwait(false);
        if (link is null)
        {
            link = context.CreateNew<AccountExternalLink>();
            (link.AccountId, link.Provider) = (accountId, service);
        }

        var code = RandomNumberGenerator.GetString(Characters, CodeLength);
        (link.CharacterName, link.CodeHash, link.CodeExpiresAt) = (characterName, GetHash(code), clock.UtcNow + CodeLifetime);
        await SaveAsync(context).ConfigureAwait(false);
        return code;
    }

    /// <summary>Links the account for which a code was made. A code works only once.</summary>
    /// <param name="service">The name of the service.</param>
    /// <param name="code">The code.</param>
    /// <param name="externalUserId">The id of the user.</param>
    /// <param name="externalDisplayName">The name of the user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, its character and the user who was linked before, if it was another one. <c>null</c>, if the code isn't valid.</returns>
    public async ValueTask<(Guid AccountId, string? CharacterName, string? PreviousUserId)?> CompleteLinkAsync(string service, string code, string externalUserId, string? externalDisplayName, CancellationToken cancellationToken = default)
    {
        using var context = provider.CreateNewPlayerContext(configuration);
        return await context.TryLinkAccountAsync(service, GetHash(code), clock.UtcNow, externalUserId, externalDisplayName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes the link of an account, and its code.</summary>
    /// <param name="service">The name of the service.</param>
    /// <param name="accountId">The id of the account.</param>
    /// <returns><c>true</c> if it was linked.</returns>
    public async ValueTask<bool> UnlinkAsync(string service, Guid accountId)
    {
        using var context = this.Open();
        if (await FindAsync(context, service, accountId).ConfigureAwait(false) is not { } link)
        {
            return false;
        }

        var wasLinked = link.ExternalUserId is not null;
        await context.DeleteAsync(link).ConfigureAwait(false);
        await SaveAsync(context).ConfigureAwait(false);
        return wasLinked;
    }

    /// <summary>Switches one kind of notifications on or off.</summary>
    /// <param name="service">The name of the service.</param>
    /// <param name="accountId">The id of the account.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>What is switched on now; <c>null</c> if the account isn't linked.</returns>
    public async ValueTask<AccountNotificationTypes?> ToggleNotificationAsync(string service, Guid accountId, AccountNotificationTypes kind)
    {
        using var context = this.Open();
        if (await FindAsync(context, service, accountId).ConfigureAwait(false) is not { ExternalUserId: not null } link)
        {
            return null;
        }

        link.Notifications ^= kind;
        await SaveAsync(context).ConfigureAwait(false);
        return link.Notifications;
    }

    private static string GetHash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant())));

    private static async ValueTask<AccountExternalLink?> FindAsync(IContext context, string service, Guid accountId)
        => (await context.GetAsync<AccountExternalLink>().ConfigureAwait(false)).FirstOrDefault(x => x.AccountId == accountId && x.Provider == service);

    private static async ValueTask SaveAsync(IContext context)
    {
        if (!await context.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("The link of the account couldn't be stored.");
        }
    }

    private IContext Open() => provider.CreateNewTypedContext(typeof(AccountExternalLink), false, configuration);
}
