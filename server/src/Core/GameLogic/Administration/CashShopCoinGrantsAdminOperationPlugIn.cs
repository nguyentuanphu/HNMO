// <copyright file="CashShopCoinGrantsAdminOperationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;
using HNMO.Interfaces;

/// <summary>Admin operation allowing operators to apply pending CashShop coin grants for an online account.</summary>
[Guid("5C8E3A61-0B7F-4D92-A4E6-19F2C7B83D05")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopCoinGrantsAdminOperationPlugIn_Name), Description = nameof(PlugInResources.CashShopCoinGrantsAdminOperationPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CashShopCoinGrantsAdminOperationPlugIn : IAdminOperationPlugIn
{
    private const string OperationName = "cash_shop_apply_grants";
    private const int MaxLoginLength = 10;

    private static readonly JsonObject Schema = new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray("loginName"),
        ["properties"] = new JsonObject
        {
            ["loginName"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = MaxLoginLength },
        },
    };

    /// <inheritdoc />
    public string Key => OperationName;

    /// <inheritdoc />
    public AdminPluginOperationInfo Operation { get; } = new(
        PlugInId: new("5C8E3A61-0B7F-4D92-A4E6-19F2C7B83D05"),
        Name: OperationName,
        Description: "Applies pending CashShop coin grants for an online account.",
        MinimumRole: "Operator",
        ReadOnly: false,
        Destructive: false,
        Idempotent: true,
        InputSchema: Schema);

    /// <inheritdoc />
    public async ValueTask<JsonObject> PreviewAsync(IGameContext context, JsonObject arguments, CancellationToken cancellationToken)
    {
        var player = await ResolveAsync(context, arguments).ConfigureAwait(false);
        return new JsonObject
        {
            ["loginName"] = player.Account!.LoginName,
            ["characterName"] = player.SelectedCharacter?.Name,
        };
    }

    /// <inheritdoc />
    public async ValueTask<JsonObject> ExecuteAsync(IGameContext context, JsonObject arguments, JsonObject? expectedPreview, CancellationToken cancellationToken)
    {
        var player = await ResolveAsync(context, arguments).ConfigureAwait(false);
        var account = player.Account!;

        if (expectedPreview is not null && expectedPreview.TryGetPropertyValue("loginName", out var expectedNode) && expectedNode is not null)
        {
            if (!TryReadString(expectedNode, out var expectedLogin))
            {
                throw new ArgumentException("Preview loginName must be a string.");
            }

            if (!string.Equals(expectedLogin, account.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Target account changed after preview.");
            }
        }

        await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
        if (CashShopActions.IsShopOpen(player))
        {
            player.Show<ICashShopViewPlugIn>(x => x.ShowPointsAsync(account));
        }

        return new JsonObject
        {
            ["loginName"] = account.LoginName,
            ["wCoinC"] = account.WCoinC,
            ["wCoinP"] = account.WCoinP,
            ["goblinPoints"] = account.GoblinPoints,
        };
    }

    private static async ValueTask<Player> ResolveAsync(IGameContext context, JsonObject arguments)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arguments);

        if (!TryReadString(arguments["loginName"], out var rawLoginName))
        {
            throw new ArgumentException($"loginName must be 1 to {MaxLoginLength} characters.");
        }

        var loginName = rawLoginName?.Trim();
        if (string.IsNullOrEmpty(loginName) || loginName.Length > MaxLoginLength)
        {
            throw new ArgumentException($"loginName must be 1 to {MaxLoginLength} characters.");
        }

        var players = await context.GetPlayersAsync().ConfigureAwait(false);
        var player = players.FirstOrDefault(p =>
            p is not OfflinePlayer
            && p.PlayerState.CurrentState == PlayerState.EnteredWorld
            && p.Account is { } acc
            && string.Equals(acc.LoginName, loginName, StringComparison.OrdinalIgnoreCase));

        return player ?? throw new ArgumentException($"Account '{loginName}' is not currently online in the game.");
    }

    private static bool TryReadString(JsonNode? node, out string? value)
    {
        if (node is JsonValue val && val.TryGetValue<string>(out var text))
        {
            value = text;
            return true;
        }

        value = null;
        return false;
    }
}
