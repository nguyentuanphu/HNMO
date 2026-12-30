#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>

namespace GameLogic::MuHelper
{
enum class PolicyTier : std::uint8_t
{
    Free = 0,
    Vip = 1,
    Locked = 2,
};

enum class AutoPlayFeature : std::size_t
{
    ManaSdPotions = 0,
    JewelDeposit = 1,
    TargetPriority = 2,
    Patrol = 3,
    Survival = 4,
    SparkleGuide = 5,
    BossFocus = 6,
    ExtrasTown = 7,
    PresetsStats = 8,
    Count = 9,
};

struct FeatureAccessDecision
{
    bool allowed = false;
    PolicyTier tier = PolicyTier::Locked;
    std::string badgeText;
};

struct AutoPlayHostPolicy
{
    bool enabled = true;
    std::array<PolicyTier, static_cast<std::size_t>(AutoPlayFeature::Count)> tiers{};

    constexpr AutoPlayHostPolicy() noexcept
    {
        tiers.fill(PolicyTier::Free);
    }
};

[[nodiscard]] PolicyTier ClampPolicyTier(int rawTier) noexcept;

[[nodiscard]] std::string_view FeatureKeyName(AutoPlayFeature feature) noexcept;

[[nodiscard]] FeatureAccessDecision EvaluateFeatureAccess(const AutoPlayHostPolicy& policy, AutoPlayFeature feature,
                                                          bool playerHasVip, bool vietnamese) noexcept;

[[nodiscard]] std::string SerializeAutoPlayPolicy(const AutoPlayHostPolicy& policy);

[[nodiscard]] AutoPlayHostPolicy DeserializeAutoPlayPolicy(std::string_view payload, bool* outHadMalformed = nullptr);
} // namespace GameLogic::MuHelper
