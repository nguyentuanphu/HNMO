#include "GameShop/ServerShopPrices.h"

#include <utility>

namespace GameShop
{
namespace
{
constexpr std::size_t kListNumberAt = 5;
constexpr std::size_t kTotalCountAt = 9;
constexpr std::size_t kFirstIndexAt = 11;
constexpr std::size_t kCountAt = 13;
constexpr std::size_t kPricesAt = 15;
constexpr std::size_t kPriceSize = 16;

std::uint32_t Read(std::span<const std::uint8_t> message, std::size_t at, std::size_t bytes)
{
    std::uint32_t value = 0;
    for (std::size_t i = 0; i < bytes; ++i)
        value |= static_cast<std::uint32_t>(message[at + i]) << (8 * i);
    return value;
}
} // namespace

std::optional<std::uint32_t> ServerShopPrices::Add(std::span<const std::uint8_t> message)
{
    if (message.size() < kPricesAt)
        return std::nullopt;
    const std::uint32_t listNumber = Read(message, kListNumberAt, 4);
    const std::size_t count = Read(message, kCountAt, 2);
    if (message.size() < kPricesAt + count * kPriceSize)
        return std::nullopt;

    if (m_ListNumber != listNumber)
    {
        m_ListNumber = listNumber;
        m_Coming.clear();
        m_Received = 0;
    }
    if (Read(message, kFirstIndexAt, 2) != m_Received)
        return std::nullopt;

    for (std::size_t i = 0; i < count; ++i)
    {
        const std::size_t at = kPricesAt + i * kPriceSize;
        const auto field = [&](std::size_t index)
        { return static_cast<std::int32_t>(Read(message, at + index * 4, 4)); };
        m_Coming[field(0)][field(1)] = {field(2), field(3)};
    }
    m_Received += count;
    if (m_Received != Read(message, kTotalCountAt, 2))
        return std::nullopt;

    m_Shown = std::exchange(m_Coming, {});
    m_HasCatalog = true;
    m_Received = 0;
    return listNumber;
}

void ServerShopPrices::SetSaleTimers(std::span<const std::uint8_t> message)
{
    constexpr std::size_t kCountAt = 5;
    constexpr std::size_t kEntriesAt = 7;
    constexpr std::size_t kEntrySize = 8;
    if (message.size() < kEntriesAt)
        return;

    const std::size_t count = Read(message, kCountAt, 2);
    const auto now = std::chrono::steady_clock::now();
    m_SaleEndsAt.clear();
    for (std::size_t i = 0; i < count; ++i)
    {
        const std::size_t at = kEntriesAt + i * kEntrySize;
        if (at + kEntrySize > message.size())
            break;
        const auto packageSeq = static_cast<std::int32_t>(Read(message, at, 4));
        const std::uint32_t secondsLeft = Read(message, at + 4, 4);
        if (secondsLeft > 0)
            m_SaleEndsAt[packageSeq] = now + std::chrono::seconds(secondsLeft);
    }
}

std::optional<std::uint32_t> ServerShopPrices::SecondsLeft(std::int32_t packageSeq) const
{
    const auto it = m_SaleEndsAt.find(packageSeq);
    if (it == m_SaleEndsAt.end())
        return std::nullopt;
    const auto remaining = std::chrono::duration_cast<std::chrono::seconds>(it->second - std::chrono::steady_clock::now()).count();
    return remaining > 0 ? static_cast<std::uint32_t>(remaining) : 0u;
}

std::wstring ServerShopPrices::FormatRemaining(std::uint32_t secondsLeft, bool isVietnamese)
{
    if (secondsLeft == 0)
        return isVietnamese ? L"Hết hạn" : L"Sale ended";
    const std::uint32_t days = secondsLeft / 86400;
    const std::uint32_t hours = (secondsLeft % 86400) / 3600;
    const std::uint32_t minutes = (secondsLeft % 3600) / 60;
    const std::uint32_t seconds = secondsLeft % 60;
    if (days > 0)
        return isVietnamese ? (L"Còn " + std::to_wstring(days) + L"n " + std::to_wstring(hours) + L"g")
                            : (std::to_wstring(days) + L"d " + std::to_wstring(hours) + L"h left");
    if (hours > 0)
        return isVietnamese ? (L"Còn " + std::to_wstring(hours) + L"g " + std::to_wstring(minutes) + L"p")
                            : (std::to_wstring(hours) + L"h " + std::to_wstring(minutes) + L"m left");
    if (minutes > 0)
        return isVietnamese ? (L"Còn " + std::to_wstring(minutes) + L"p " + std::to_wstring(seconds) + L"s")
                            : (std::to_wstring(minutes) + L"m " + std::to_wstring(seconds) + L"s left");
    return isVietnamese ? (L"Còn " + std::to_wstring(seconds) + L"s")
                        : (std::to_wstring(seconds) + L"s left");
}

void ServerShopPrices::Clear()
{
    m_Shown.clear();
    m_Coming.clear();
    m_SaleEndsAt.clear();
    m_HasCatalog = false;
    m_ListNumber.reset();
    m_Received = 0;
}

bool ServerShopPrices::ContainsPackage(std::int32_t packageSeq) const
{
    return m_Shown.find(packageSeq) != m_Shown.end();
}

bool ServerShopPrices::IsPackageForSale(std::int32_t packageSeq, std::int32_t salesFlag, std::int32_t deleteFlag) const
{
    if (deleteFlag == kDeleteFlagDeleted || salesFlag == kSalesFlagNotForSale)
        return false;
    if (m_HasCatalog && !ContainsPackage(packageSeq))
        return false;
    return true;
}

std::optional<ServerPrice> ServerShopPrices::Of(std::int32_t packageSeq, std::int32_t priceSeq) const
{
    const auto package = m_Shown.find(packageSeq);
    if (package == m_Shown.end())
        return std::nullopt;
    const OptionPrices& options = package->second;
    if (const auto option = options.find(priceSeq); option != options.end())
        return option->second;
    if (const auto whole = options.find(0); whole != options.end())
        return whole->second;
    if (priceSeq == 0 && options.size() == 1)
        return options.begin()->second;
    return std::nullopt;
}

const wchar_t* ServerShopPrices::UnitOf(std::int32_t cashType)
{
    switch (cashType)
    {
    case 508:
        return L"W Coin(C)";
    case 509:
        return L"W Coin(P)";
    case 0:
        return L"Point";
    default:
        return nullptr;
    }
}

ServerShopPrices::BuyPacketFields ServerShopPrices::ResolveBuyPacketFields(
    std::int32_t packageSeq,
    std::int32_t displayCategorySeq,
    std::int32_t priceCount,
    std::int32_t selectedPriceSeq,
    std::uint16_t packageItemCode,
    std::uint16_t optionItemCode,
    std::int32_t fallbackScriptCashType,
    std::int32_t fallbackScriptPrice,
    std::int32_t* outEffectivePrice) const
{
    BuyPacketFields fields;
    fields.packageMainIndex = static_cast<std::uint32_t>(packageSeq > 0 ? packageSeq : 0);
    fields.category = static_cast<std::uint32_t>(displayCategorySeq >= 0 ? displayCategorySeq : 0);
    fields.productMainIndex =
        (priceCount > 1 && selectedPriceSeq > 0) ? static_cast<std::uint32_t>(selectedPriceSeq) : 0u;
    fields.itemIndex = (priceCount > 1 && optionItemCode != 0 && optionItemCode != 65535) ? optionItemCode
                                                                                          : packageItemCode;

    const std::int32_t lookupSeq =
        (priceCount > 1 && selectedPriceSeq > 0) ? selectedPriceSeq : 0;
    if (const auto told = Of(packageSeq, lookupSeq))
    {
        fields.coinIndex = static_cast<std::uint32_t>(told->cashType);
        if (outEffectivePrice != nullptr)
            *outEffectivePrice = told->price;
    }
    else
    {
        fields.coinIndex = static_cast<std::uint32_t>(fallbackScriptCashType);
        if (outEffectivePrice != nullptr)
            *outEffectivePrice = fallbackScriptPrice;
    }
    fields.mileageFlag = 0;
    return fields;
}
} // namespace GameShop
