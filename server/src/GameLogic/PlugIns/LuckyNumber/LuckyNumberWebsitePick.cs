// <copyright file="LuckyNumberWebsitePick.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LuckyNumber;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>
/// A pick on the website at the same price as in the game. It is paid by the character of the account which has the most
/// Zen. The caller makes sure that the account is offline and stays it.
/// </summary>
public static class LuckyNumberWebsitePick
{
    /// <summary>The result when no character has enough Zen.</summary>
    public const string NotEnoughZen = "notEnoughZen";

    /// <summary>The result when the pick couldn't be saved.</summary>
    public const string Busy = "busy";

    /// <summary>Takes the price from the account and picks the number.</summary>
    /// <param name="context">The context in which the account was loaded.</param>
    /// <param name="account">The account.</param>
    /// <param name="engine">The lucky number engine.</param>
    /// <param name="number">The picked number.</param>
    /// <param name="utcNow">The current time.</param>
    /// <param name="cancellationToken">The cancellation token, which counts until the price is taken.</param>
    /// <returns>The name of a <see cref="LuckyNumberPickResult"/>, <see cref="NotEnoughZen"/> or <see cref="Busy"/>.</returns>
    public static async ValueTask<string> PickAsync(IPlayerContext context, Account account, LuckyNumberEngine engine, int number, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var check = engine.CheckPick(account.LoginName, number, utcNow);
        if (check != LuckyNumberPickResult.Success)
        {
            return check.ToString();
        }

        var cost = Math.Max(0, engine.Configuration.EntryCostZen);
        if (cost == 0)
        {
            return engine.Pick(account.LoginName, account.LoginName, number, utcNow, "website").ToString();
        }

        var payer = account.Characters.Where(c => c.Inventory is not null).OrderByDescending(c => c.Inventory!.Money).ThenBy(c => c.Name, StringComparer.Ordinal).FirstOrDefault();
        if (payer?.Inventory is not { } inventory || inventory.Money < cost)
        {
            return NotEnoughZen;
        }

        // Saved like a pick in the game: if the server stops before the pick is written, the next login of the account
        // writes it, or gives the Zen back.
        inventory.Money -= cost;
        var accountId = account.GetId();
        var operationId = Guid.NewGuid();
        var detail = JsonSerializer.Serialize(new LuckyNumberChange { LoginName = account.LoginName, CharacterName = payer.Name, Number = number, Cost = cost, Source = "website" });
        var request = new AssetOperationRequest(operationId, accountId, LuckyNumberPlugIn.OperationKind, AssetOperationCommitter.PayloadHash(detail), "website", detail, [], LuckyNumberPlugIn.OperationKind, 1);
        if (await context.SaveChangesWithAssetOperationAsync(request, cancellationToken).ConfigureAwait(false) != AssetCommitStatus.Committed)
        {
            return Busy;
        }

        var result = engine.PickOnce(operationId, account.LoginName, payer.Name, number, utcNow, "website");
        if (result != LuckyNumberPickResult.Success)
        {
            inventory.Money += cost;
        }

        var kind = $"{LuckyNumberPlugIn.OperationKind}-closed";
        var closing = new AssetOperationRequest(Guid.NewGuid(), accountId, kind, AssetOperationCommitter.PayloadHash($"{kind}|{operationId:N}"), "website", null, [], DeliveredOperationId: operationId, DeliveredCount: 1);
        if (await context.SaveChangesWithAssetOperationAsync(closing, CancellationToken.None).ConfigureAwait(false) == AssetCommitStatus.Committed)
        {
            engine.Forget(operationId);
        }

        return result.ToString();
    }
}
