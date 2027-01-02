#pragma once

#include <chrono>
#include <cstdint>
#include <map>
#include <optional>
#include <span>
#include <string>
#include <vector>

namespace GameShop
{
// A price as the server charges it, with the script's number of its coin.
struct ServerPrice
{
    std::int32_t price = 0;
    std::int32_t cashType = 0;
};

// The prices the server charges, which the host may have changed (D2 16, CashShopPricesExtended). They are shown
// instead of the script's as soon as all parts of their list are here; a list with a part missing is never shown.
class ServerShopPrices
{
public:
    static constexpr std::int32_t kSalesFlagForSale = 182;
    static constexpr std::int32_t kSalesFlagNotForSale = 183;
    static constexpr std::int32_t kDeleteFlagDeleted = 180;
    static constexpr std::int32_t kDeleteFlagActive = 181;

    // Takes a message with a part of a list. Returns the number of the list when it is whole: it is shown from then on.
    std::optional<std::uint32_t> Add(std::span<const std::uint8_t> message);
    // Takes companion packet C2 F5 88 (seconds left per package, using monotonic steady_clock).
    void SetSaleTimers(std::span<const std::uint8_t> message);
    void Clear();

    [[nodiscard]] std::optional<std::uint32_t> SecondsLeft(std::int32_t packageSeq) const;
    [[nodiscard]] static std::wstring FormatRemaining(std::uint32_t secondsLeft, bool isVietnamese);

    [[nodiscard]] bool HasCatalog() const { return m_HasCatalog; }
    [[nodiscard]] bool ContainsPackage(std::int32_t packageSeq) const;
    [[nodiscard]] bool IsPackageForSale(std::int32_t packageSeq,
                                        std::int32_t salesFlag = kSalesFlagForSale,
                                        std::int32_t deleteFlag = kDeleteFlagActive) const;

    // What the server charges for a package and the price option sent with it (0: the package has one price).
    [[nodiscard]] std::optional<ServerPrice> Of(std::int32_t packageSeq, std::int32_t priceSeq) const;

    // The unit the script writes behind the prices of a coin; null for an unknown one.
    [[nodiscard]] static const wchar_t* UnitOf(std::int32_t cashType);

    struct BuyPacketFields
    {
        std::uint32_t packageMainIndex = 0;
        std::uint32_t category = 0;
        std::uint32_t productMainIndex = 0;
        std::uint16_t itemIndex = 0;
        std::uint32_t coinIndex = 0;
        std::uint8_t mileageFlag = 0;
    };

    /// Resolves wire buy-packet fields aligned with server CashShopItemBuyRequestHandlerPlugIn / PurchaseAsync
    /// across single-option (`priceSeq = 0`), multi-option (`selectedPriceSeq > 0`), and bundle (`packageItemCode = 0/65535`) flows.
    [[nodiscard]] BuyPacketFields ResolveBuyPacketFields(std::int32_t packageSeq,
                                                         std::int32_t displayCategorySeq,
                                                         std::int32_t priceCount,
                                                         std::int32_t selectedPriceSeq,
                                                         std::uint16_t packageItemCode,
                                                         std::uint16_t optionItemCode,
                                                         std::int32_t fallbackScriptCashType,
                                                         std::int32_t fallbackScriptPrice,
                                                         std::int32_t* outEffectivePrice = nullptr) const;

private:
    using OptionPrices = std::map<std::int32_t, ServerPrice>;

    std::map<std::int32_t, OptionPrices> m_Shown;
    std::map<std::int32_t, OptionPrices> m_Coming;
    std::map<std::int32_t, std::chrono::steady_clock::time_point> m_SaleEndsAt;
    bool m_HasCatalog = false;
    std::optional<std::uint32_t> m_ListNumber;
    std::size_t m_Received = 0;
};
} // namespace GameShop
