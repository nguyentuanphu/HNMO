#include "GameShop/GiftMode.h"

namespace GameShop
{
bool GiftMode::Toggle()
{
    m_on = !m_on;
    return m_on;
}

PackageAction GiftMode::Choose(bool giftable, int priceCount)
{
    if (m_on && !giftable)
        return PackageAction::NotGiftable;
    if (priceCount < 1)
        return PackageAction::None;
    if (priceCount > 1)
        return m_on ? PackageAction::GiftOption : PackageAction::BuyOption;
    if (!m_on)
        return PackageAction::Buy;

    End();
    return PackageAction::Gift;
}
} // namespace GameShop
