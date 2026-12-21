// <copyright file="DiscordServerProvisioner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;

/// <summary>
/// Existing Discord channel snapshot used for provisioning adoption and channel discovery.
/// </summary>
/// <param name="Id">Channel snowflake ID.</param>
/// <param name="Name">Channel name.</param>
/// <param name="CategoryId">Parent category ID, if any.</param>
/// <param name="IsPrivate">Whether <c>@everyone</c> is denied ViewChannel.</param>
public sealed record DiscordExistingChannel(ulong Id, string Name, ulong? CategoryId, bool IsPrivate);

/// <summary>
/// Permission overwrite directive emitted in safe bot-first order.
/// </summary>
/// <param name="Target">Target identifier (<c>bot</c>, <c>everyone</c>, or <c>role:&lt;id&gt;</c>).</param>
/// <param name="TargetId">Role or user ID (0 for <c>@everyone</c>).</param>
/// <param name="IsUser">Whether the target is a user overwrite rather than a role overwrite.</param>
/// <param name="Allow">Allowed access flags.</param>
/// <param name="Deny">Denied access flags.</param>
public sealed record DiscordChannelOverwriteSpec(
    string Target,
    ulong TargetId,
    bool IsUser,
    DiscordChannelAccess Allow,
    DiscordChannelAccess Deny);

/// <summary>
/// Abstraction over Discord guild mutations so provisioning logic is fully testable without live Gateway calls.
/// </summary>
public interface IDiscordProvisioningTarget
{
    /// <summary>Gets the bot's own Discord user ID.</summary>
    ulong BotUserId { get; }

    /// <summary>Gets the <c>@everyone</c> role ID.</summary>
    ulong EveryoneRoleId { get; }

    /// <summary>Lists existing roles on the guild.</summary>
    /// <returns>The roles.</returns>
    ValueTask<IReadOnlyList<DiscordRoleDescriptor>> GetRolesAsync();

    /// <summary>Creates a role.</summary>
    /// <param name="role">Role specification.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created role ID.</returns>
    ValueTask<ulong> CreateRoleAsync(HnmoDiscordRoleBlueprint role, CancellationToken cancellationToken);

    /// <summary>Lists existing category channels on the guild.</summary>
    /// <returns>Existing categories.</returns>
    ValueTask<IReadOnlyList<DiscordExistingChannel>> GetCategoriesAsync();

    /// <summary>Lists existing text/announcement channels on the guild.</summary>
    /// <returns>Existing channels.</returns>
    ValueTask<IReadOnlyList<DiscordExistingChannel>> GetChannelsAsync();

    /// <summary>Creates a category channel with ordered overwrites.</summary>
    /// <param name="category">Category layout.</param>
    /// <param name="overwrites">Ordered permission overwrites.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created category ID.</returns>
    ValueTask<ulong> CreateCategoryAsync(HnmoDiscordCategoryBlueprint category, IReadOnlyList<DiscordChannelOverwriteSpec> overwrites, CancellationToken cancellationToken);

    /// <summary>Creates a text or announcement channel inside an optional category with ordered overwrites.</summary>
    /// <param name="channel">Channel layout.</param>
    /// <param name="categoryId">Parent category ID.</param>
    /// <param name="overwrites">Ordered permission overwrites.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created channel ID.</returns>
    ValueTask<ulong> CreateChannelAsync(HnmoDiscordChannelBlueprint channel, ulong? categoryId, IReadOnlyList<DiscordChannelOverwriteSpec> overwrites, CancellationToken cancellationToken);
}

/// <summary>
/// Idempotently provisions Discord roles, categories, and channels with fail-closed private staff security (spec §5.6).
/// </summary>
public static class DiscordServerProvisioner
{
    /// <summary>Required bot permissions reported by server diagnostics (excluding ManageEvents unless enabled).</summary>
    public static readonly IReadOnlyList<string> BaseRequiredPermissions =
    [
        "ViewChannel",
        "SendMessages",
        "EmbedLinks",
        "ReadMessageHistory",
        "AddReactions",
        "ManageChannels",
        "ManageRoles",
        "ManageMessages",
    ];

    /// <summary>
    /// Discovers existing layout channel IDs without modifying the guild.
    /// Prefers channels inside matching categories and skips non-private channels for private layout categories.
    /// </summary>
    /// <param name="layout">The server layout.</param>
    /// <param name="categories">Existing guild categories.</param>
    /// <param name="channels">Existing guild channels.</param>
    /// <returns>Discovered channel IDs keyed by layout channel key.</returns>
    public static IReadOnlyDictionary<string, ulong> FindChannels(
        DiscordServerLayout layout,
        IReadOnlyCollection<DiscordExistingChannel> categories,
        IReadOnlyCollection<DiscordExistingChannel> channels)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(channels);

        var result = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);

        foreach (var categoryLayout in layout.Categories)
        {
            var isPrivateCategory = categoryLayout.VisibleTo is { Count: > 0 };
            var matchingCategory = categories.FirstOrDefault(c =>
                string.Equals(c.Name, categoryLayout.Name, StringComparison.OrdinalIgnoreCase));

            foreach (var channelLayout in categoryLayout.Channels)
            {
                DiscordExistingChannel? match = null;
                if (matchingCategory is not null)
                {
                    match = channels.FirstOrDefault(c =>
                        c.CategoryId == matchingCategory.Id
                        && string.Equals(c.Name, channelLayout.Name, StringComparison.OrdinalIgnoreCase)
                        && (!isPrivateCategory || c.IsPrivate));
                }

                match ??= channels.FirstOrDefault(c =>
                    string.Equals(c.Name, channelLayout.Name, StringComparison.OrdinalIgnoreCase)
                    && (!isPrivateCategory || c.IsPrivate));

                if (match is not null)
                {
                    result[channelLayout.Key] = match.Id;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Builds ordered permission overwrites: bot first, <c>@everyone</c> second, visible roles third.
    /// </summary>
    /// <param name="botUserId">Bot user ID.</param>
    /// <param name="everyoneRoleId"><c>@everyone</c> role ID.</param>
    /// <param name="isPrivate">Whether the category/channel is restricted.</param>
    /// <param name="isReadOnly">Whether non-privileged roles are denied SendMessages.</param>
    /// <param name="visibleRoleIds">Resolved role IDs listed in <c>visibleTo</c>.</param>
    /// <returns>The ordered overwrite specs.</returns>
    public static IReadOnlyList<DiscordChannelOverwriteSpec> BuildOverwrites(
        ulong botUserId,
        ulong everyoneRoleId,
        bool isPrivate,
        bool isReadOnly,
        IReadOnlyList<ulong> visibleRoleIds)
    {
        var overwrites = new List<DiscordChannelOverwriteSpec>(2 + visibleRoleIds.Count)
        {
            new("bot", botUserId, IsUser: true, DiscordChannelAccess.View | DiscordChannelAccess.Send, DiscordChannelAccess.None),
        };

        var everyoneDeny = DiscordChannelAccess.None;
        if (isPrivate)
        {
            everyoneDeny |= DiscordChannelAccess.View;
        }

        if (isReadOnly)
        {
            everyoneDeny |= DiscordChannelAccess.Send;
        }

        overwrites.Add(new("everyone", everyoneRoleId, IsUser: false, DiscordChannelAccess.None, everyoneDeny));

        var roleAllow = isReadOnly
            ? DiscordChannelAccess.View
            : DiscordChannelAccess.View | DiscordChannelAccess.Send;

        foreach (var roleId in visibleRoleIds)
        {
            overwrites.Add(new($"role:{roleId}", roleId, IsUser: false, roleAllow, DiscordChannelAccess.None));
        }

        return overwrites;
    }

    /// <summary>
    /// Idempotently creates missing roles, categories, and channels on <paramref name="target"/>.
    /// Private categories are skipped (never created public) when any required role is missing or failed.
    /// </summary>
    /// <param name="layout">The server layout.</param>
    /// <param name="target">The guild mutation target.</param>
    /// <param name="privateRolesMissingReason">Localized reason string for skipped private categories.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Summary of created, adopted, and failed entries.</returns>
    public static async ValueTask<DiscordProvisioningResult> ProvisionAsync(
        DiscordServerLayout layout,
        IDiscordProvisioningTarget target,
        string privateRolesMissingReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(target);

        var result = new DiscordProvisioningResult();
        var existingRoles = (await target.GetRolesAsync().ConfigureAwait(false))
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

        var resolvedRoleIds = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in layout.Roles)
        {
            if (existingRoles.TryGetValue(role.Name, out var existingRoleId))
            {
                resolvedRoleIds[role.Key] = existingRoleId;
                result.Adopted.Add($"@{role.Name}");
                continue;
            }

            try
            {
                var createdId = await target.CreateRoleAsync(role, cancellationToken).ConfigureAwait(false);
                resolvedRoleIds[role.Key] = createdId;
                result.Created.Add($"@{role.Name}");
            }
            catch (Exception ex)
            {
                result.Failed.Add((role.Name, DiscordSecretRedactor.Redact(ex)));
            }
        }

        var existingCategories = await target.GetCategoriesAsync().ConfigureAwait(false);
        var existingChannels = await target.GetChannelsAsync().ConfigureAwait(false);

        foreach (var category in layout.Categories)
        {
            var isPrivate = category.VisibleTo is { Count: > 0 };
            var visibleRoleIds = new List<ulong>();
            if (isPrivate)
            {
                var missingRole = false;
                foreach (var roleKey in category.VisibleTo!)
                {
                    if (!resolvedRoleIds.TryGetValue(roleKey, out var roleId))
                    {
                        missingRole = true;
                        break;
                    }

                    visibleRoleIds.Add(roleId);
                }

                if (missingRole)
                {
                    result.Failed.Add((category.Name, privateRolesMissingReason));
                    continue;
                }
            }

            var existingCategory = existingCategories.FirstOrDefault(c =>
                string.Equals(c.Name, category.Name, StringComparison.OrdinalIgnoreCase));

            ulong? categoryId;
            if (existingCategory is not null)
            {
                categoryId = existingCategory.Id;
                result.Adopted.Add(category.Name);
            }
            else
            {
                try
                {
                    var catOverwrites = BuildOverwrites(target.BotUserId, target.EveryoneRoleId, isPrivate, isReadOnly: false, visibleRoleIds);
                    categoryId = await target.CreateCategoryAsync(category, catOverwrites, cancellationToken).ConfigureAwait(false);
                    result.Created.Add(category.Name);
                }
                catch (Exception ex)
                {
                    result.Failed.Add((category.Name, DiscordSecretRedactor.Redact(ex)));
                    continue;
                }
            }

            foreach (var channel in category.Channels)
            {
                var match = existingChannels.FirstOrDefault(c =>
                        c.CategoryId == categoryId
                        && string.Equals(c.Name, channel.Name, StringComparison.OrdinalIgnoreCase))
                    ?? existingChannels.FirstOrDefault(c =>
                        string.Equals(c.Name, channel.Name, StringComparison.OrdinalIgnoreCase)
                        && (!isPrivate || c.IsPrivate));

                if (match is not null)
                {
                    result.Adopted.Add($"#{channel.Name}");
                    continue;
                }

                try
                {
                    var channelOverwrites = BuildOverwrites(target.BotUserId, target.EveryoneRoleId, isPrivate, channel.IsReadOnly, visibleRoleIds);
                    await target.CreateChannelAsync(channel, categoryId, channelOverwrites, cancellationToken).ConfigureAwait(false);
                    result.Created.Add($"#{channel.Name}");
                }
                catch (Exception ex)
                {
                    result.Failed.Add(($"#{channel.Name}", DiscordSecretRedactor.Redact(ex)));
                }
            }
        }

        return result;
    }
}
