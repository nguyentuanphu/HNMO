// <copyright file="CoinExchangeService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CoinExchange;

/// <summary>
/// Guards coin-only and mixed token exchanges so no token is taken when a coin-only exchange cannot pay,
/// mixed exchanges still grant items/Zen while clearly reporting omitted coins, and the waiting coin entry
/// is stored BEFORE goods are handed out (if it cannot be stored, nothing is handed out).
/// </summary>
public static class CoinExchangeService
{
    /// <summary>Evaluates and executes a token exchange following strict store-before-handout ordering.</summary>
    /// <param name="request">The exchange descriptor.</param>
    /// <param name="storeWaitingCoinAsync">Persists the waiting coin entry and returns <c>true</c> only after durable commit.</param>
    /// <param name="takeTokensAndHandOutAsync">Takes tokens and hands out allowed rewards (receiving <c>grantCoins</c>).</param>
    /// <returns>The <see cref="CoinExchangeResult"/>.</returns>
    public static async ValueTask<CoinExchangeResult> ExecuteAsync(
        CoinExchangeRequest request,
        Func<string, ValueTask<bool>> storeWaitingCoinAsync,
        Func<bool, ValueTask> takeTokensAndHandOutAsync)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(storeWaitingCoinAsync);
        ArgumentNullException.ThrowIfNull(takeTokensAndHandOutAsync);

        var hasCoins = request.Coins > 0;
        var hasOtherGoods = request.Zen > 0 || request.ItemCount > 0;
        var coinsBlocked = !request.ShopEnabled || request.TokensBoundToCharacter;

        if (hasCoins && coinsBlocked)
        {
            if (!hasOtherGoods)
            {
                var (code, en, vi) = !request.ShopEnabled
                    ? ("shopDisabled", "Coin exchange is unavailable while the shop is disabled.", "Không thể đổi coin khi cửa hàng đang tắt.")
                    : ("boundTokens", "Bound tokens do not grant coins, so nothing was taken.", "Xu khóa không thể đổi ra coin nên không bị thu hồi.");
                return new CoinExchangeResult(false, false, false, false, code, en, vi);
            }

            await takeTokensAndHandOutAsync(false).ConfigureAwait(false);
            var (mixedEn, mixedVi) = !request.ShopEnabled
                ? ("Items/Zen were granted; coins were omitted because the shop is disabled.", "Đã trao vật phẩm/Zen; không trao coin vì cửa hàng đang tắt.")
                : ("Items/Zen were granted; coins were omitted because these tokens are bound.", "Đã trao vật phẩm/Zen; không trao coin vì xu bị khóa nhân vật.");
            return new CoinExchangeResult(true, false, true, false, string.Empty, mixedEn, mixedVi);
        }

        var waitingStored = false;
        if (hasCoins)
        {
            try
            {
                waitingStored = await storeWaitingCoinAsync(request.Reference).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Failure to store waiting coin entry must abort before taking tokens or handing out goods.
            catch
#pragma warning restore CA1031
            {
                waitingStored = false;
            }

            if (!waitingStored)
            {
                return new CoinExchangeResult(
                    false,
                    false,
                    false,
                    false,
                    "waitingCoinStoreFailed",
                    "Could not record the waiting coin grant; no tokens were taken and no items were handed out.",
                    "Không thể lưu mục chờ coin; không thu xu và không trao vật phẩm.");
            }
        }

        await takeTokensAndHandOutAsync(hasCoins).ConfigureAwait(false);
        return new CoinExchangeResult(true, hasCoins, false, waitingStored, string.Empty, string.Empty, string.Empty);
    }
}
