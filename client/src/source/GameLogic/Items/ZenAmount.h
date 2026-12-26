#pragma once

#include <algorithm>
#include <cstdint>
#include <string_view>

namespace GameLogic::Items
{
// Most zen the vault and the inventory hold by default on the server (GameConfiguration.MaximumVaultMoney
// and MaximumInventoryMoney). It is also the most CharacterMachine->StorageGold (an int) can hold. A host
// may set a lower maximum; then the server refuses the move.
constexpr std::int64_t kMaxVaultZen = 2'147'483'647;
constexpr std::int64_t kMaxInventoryZen = 2'147'483'647;

[[nodiscard]] constexpr int DigitCount(std::int64_t value)
{
    int digits = 1;
    for (; value >= 10; value /= 10)
        ++digits;
    return digits;
}

// The longest input worth accepting.
constexpr int kMaxVaultZenDigits = DigitCount(kMaxVaultZen);
constexpr int kMaxTradeZenDigits = DigitCount(kMaxInventoryZen);

// Most zen a single move can carry, given what the vault and the inventory hold. Never negative.
[[nodiscard]] constexpr std::int64_t MaxVaultDeposit(std::int64_t inventoryZen, std::int64_t vaultZen)
{
    return std::max<std::int64_t>(0, std::min(inventoryZen, kMaxVaultZen - vaultZen));
}

[[nodiscard]] constexpr std::int64_t MaxVaultWithdraw(std::int64_t vaultZen, std::int64_t inventoryZen)
{
    return std::max<std::int64_t>(0, std::min(vaultZen, kMaxInventoryZen - inventoryZen));
}

// Parses the leading digits, like _wtoi. Empty input is 0. Stops reading once the amount is above
// kMaxVaultZen, so a longer input can't overflow: any result above it is too much for a move.
[[nodiscard]] inline std::int64_t ParseVaultZenAmount(std::wstring_view text)
{
    std::int64_t amount = 0;
    for (const wchar_t digit : text)
    {
        if (digit < L'0' || digit > L'9' || amount > kMaxVaultZen)
            break;
        amount = amount * 10 + (digit - L'0');
    }
    return amount;
}

// The amount typed for a trade or a store price: at most what an inventory can hold.
[[nodiscard]] inline int ParseTradeZenAmount(std::wstring_view text)
{
    return static_cast<int>(std::min(ParseVaultZenAmount(text), kMaxInventoryZen));
}
} // namespace GameLogic::Items
