// <copyright file="GiftBoxActivityPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Tracks active account timestamps when real players enter or leave the game world.</summary>
[Guid("22fa3c8e-5e29-48ab-9c1b-1375b4b90c74")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GiftBoxActivityPlugIn_Name), Description = nameof(PlugInResources.GiftBoxActivityPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GiftBoxActivityPlugIn : IPlayerStateChangedPlugIn
{
    private const string SectionKey = "giftBoxActivity";

    /// <summary>Gets or sets the state store file key.</summary>
    public string? FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets the persistent state store.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        var entered = previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld;
        var left = (previousState == PlayerState.EnteredWorld || previousState == PlayerState.CharacterSelection)
            && (currentState == PlayerState.Disconnected || currentState == PlayerState.CharacterSelection);
        if (!entered && !left)
        {
            return default;
        }

        if (player.Account is not { IsBot: false, IsTemplate: false, LoginName.Length: > 0 } account
            || player.IsTemplatePlayer
            || player.GameContext.Restrictions.IsTestAccount(account))
        {
            return default;
        }

        try
        {
            var now = player.GameContext.Clock.UtcNow;
            var charName = player.SelectedCharacter?.Name ?? string.Empty;
            this.StateStore.Update<ActivityState>(this.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                next.LastActiveByAccount[account.LoginName] = new AccountActivityEntry
                {
                    AccountName = account.LoginName,
                    CharacterName = charName,
                    LastSeenUtc = now,
                    Online = entered,
                };
                return next;
            });
        }
#pragma warning disable CA1031 // Tracking failure must not interrupt player login or logout.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogWarning(ex, "Could not record gift box account activity for {Account}.", account.LoginName);
        }

        return default;
    }

    /// <summary>Gets recorded account activity for <paramref name="accountName"/>, if any.</summary>
    /// <param name="accountName">The account login name.</param>
    /// <returns>Last recorded UTC timestamp or <c>null</c>.</returns>
    public DateTime? GetLastSeenUtc(string accountName)
    {
        var state = this.StateStore.Read<ActivityState>(this.FileName, SectionKey);
        return state is not null && state.LastActiveByAccount.TryGetValue(accountName, out var entry) ? entry.LastSeenUtc : null;
    }

    private sealed class ActivityState
    {
        public Dictionary<string, AccountActivityEntry> LastActiveByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class AccountActivityEntry
    {
        public string AccountName { get; set; } = string.Empty;

        public string CharacterName { get; set; } = string.Empty;

        public DateTime LastSeenUtc { get; set; }

        public bool Online { get; set; }
    }
}
