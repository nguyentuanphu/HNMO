#pragma once

namespace GameShop
{
// What a click on a package's button opens.
enum class PackageAction
{
    None,
    Buy,
    BuyOption,  // Several prices: the player picks one to buy.
    Gift,
    GiftOption, // Several prices: the player picks one to give.
    NotGiftable,
};

// The gift button: while it is on, a click on a package gives it instead of buying it. The player always picks the
// package; another category or page doesn't end the mode.
class GiftMode
{
public:
    // The gift button. True when the mode is on now.
    bool Toggle();
    // The shop closed, or the player picked the price of the package to give.
    void End() { m_on = false; }
    [[nodiscard]] bool IsOn() const { return m_on; }

    // The click on a package. Ends the mode when that completes the choice.
    PackageAction Choose(bool giftable, int priceCount);

private:
    bool m_on = false;
};
} // namespace GameShop
