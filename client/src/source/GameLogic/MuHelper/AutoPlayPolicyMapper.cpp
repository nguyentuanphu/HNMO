#include "GameLogic/MuHelper/AutoPlayPolicyMapper.h"

#include <algorithm>
#include <cctype>
#include <sstream>

namespace GameLogic::MuHelper
{
namespace
{
[[nodiscard]] std::string_view Trim(std::string_view sv) noexcept
{
    while (!sv.empty() && std::isspace(static_cast<unsigned char>(sv.front())))
    {
        sv.remove_prefix(1);
    }
    while (!sv.empty() && std::isspace(static_cast<unsigned char>(sv.back())))
    {
        sv.remove_suffix(1);
    }
    return sv;
}

[[nodiscard]] bool EqualsIgnoreCase(std::string_view a, std::string_view b) noexcept
{
    if (a.size() != b.size())
    {
        return false;
    }
    for (std::size_t i = 0; i < a.size(); ++i)
    {
        if (std::tolower(static_cast<unsigned char>(a[i])) != std::tolower(static_cast<unsigned char>(b[i])))
        {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool ParseTierToken(std::string_view token, PolicyTier& outTier) noexcept
{
    if (EqualsIgnoreCase(token, "free") || token == "0")
    {
        outTier = PolicyTier::Free;
        return true;
    }
    if (EqualsIgnoreCase(token, "vip") || token == "1")
    {
        outTier = PolicyTier::Vip;
        return true;
    }
    if (EqualsIgnoreCase(token, "locked") || token == "2")
    {
        outTier = PolicyTier::Locked;
        return true;
    }
    return false;
}

[[nodiscard]] std::string_view TierToken(PolicyTier tier) noexcept
{
    switch (tier)
    {
    case PolicyTier::Free:
        return "free";
    case PolicyTier::Vip:
        return "vip";
    case PolicyTier::Locked:
    default:
        return "locked";
    }
}
} // namespace

PolicyTier ClampPolicyTier(int rawTier) noexcept
{
    if (rawTier <= 0)
    {
        return PolicyTier::Free;
    }
    if (rawTier == 1)
    {
        return PolicyTier::Vip;
    }
    return PolicyTier::Locked;
}

std::string_view FeatureKeyName(AutoPlayFeature feature) noexcept
{
    switch (feature)
    {
    case AutoPlayFeature::ManaSdPotions:
        return "mana_sd_potions";
    case AutoPlayFeature::JewelDeposit:
        return "jewel_deposit";
    case AutoPlayFeature::TargetPriority:
        return "target_priority";
    case AutoPlayFeature::Patrol:
        return "patrol";
    case AutoPlayFeature::Survival:
        return "survival";
    case AutoPlayFeature::SparkleGuide:
        return "sparkle_guide";
    case AutoPlayFeature::BossFocus:
        return "boss_focus";
    case AutoPlayFeature::ExtrasTown:
        return "extras_town";
    case AutoPlayFeature::PresetsStats:
        return "presets_stats";
    case AutoPlayFeature::Count:
    default:
        return "unknown";
    }
}

FeatureAccessDecision EvaluateFeatureAccess(const AutoPlayHostPolicy& policy, AutoPlayFeature feature,
                                            bool playerHasVip, bool vietnamese) noexcept
{
    const auto idx = static_cast<std::size_t>(feature);
    if (idx >= static_cast<std::size_t>(AutoPlayFeature::Count))
    {
        return {false, PolicyTier::Locked, vietnamese ? "Không hợp lệ" : "Invalid"};
    }

    if (!policy.enabled)
    {
        return {false, PolicyTier::Locked, vietnamese ? "Chủ server đã tắt" : "Disabled by host"};
    }

    const PolicyTier tier = policy.tiers[idx];
    switch (tier)
    {
    case PolicyTier::Free:
        return {true, tier, {}};
    case PolicyTier::Vip:
        if (playerHasVip)
        {
            return {true, tier, {}};
        }
        return {false, tier, vietnamese ? "Chỉ dành cho VIP" : "VIP Only"};
    case PolicyTier::Locked:
    default:
        return {false, PolicyTier::Locked, vietnamese ? "Chủ server đã tắt" : "Disabled by host"};
    }
}

std::string SerializeAutoPlayPolicy(const AutoPlayHostPolicy& policy)
{
    std::ostringstream oss;
    oss << "enabled=" << (policy.enabled ? "1" : "0");
    for (std::size_t i = 0; i < static_cast<std::size_t>(AutoPlayFeature::Count); ++i)
    {
        const auto feature = static_cast<AutoPlayFeature>(i);
        oss << ";" << FeatureKeyName(feature) << "=" << TierToken(policy.tiers[i]);
    }
    return oss.str();
}

AutoPlayHostPolicy DeserializeAutoPlayPolicy(std::string_view payload, bool* outHadMalformed)
{
    AutoPlayHostPolicy policy;
    bool malformed = false;

    std::size_t pos = 0;
    while (pos <= payload.size())
    {
        const std::size_t sep = payload.find_first_of(";\n", pos);
        const std::string_view entry =
            Trim((sep == std::string_view::npos) ? payload.substr(pos) : payload.substr(pos, sep - pos));
        if (!entry.empty())
        {
            const std::size_t eq = entry.find('=');
            if (eq == std::string_view::npos || eq == 0)
            {
                malformed = true;
            }
            else
            {
                const std::string_view key = Trim(entry.substr(0, eq));
                const std::string_view val = Trim(entry.substr(eq + 1));

                if (EqualsIgnoreCase(key, "enabled"))
                {
                    if (val == "1" || EqualsIgnoreCase(val, "true"))
                    {
                        policy.enabled = true;
                    }
                    else if (val == "0" || EqualsIgnoreCase(val, "false"))
                    {
                        policy.enabled = false;
                    }
                    else
                    {
                        malformed = true;
                    }
                }
                else
                {
                    bool matchedKnown = false;
                    for (std::size_t i = 0; i < static_cast<std::size_t>(AutoPlayFeature::Count); ++i)
                    {
                        if (EqualsIgnoreCase(key, FeatureKeyName(static_cast<AutoPlayFeature>(i))))
                        {
                            PolicyTier parsed{};
                            if (ParseTierToken(val, parsed))
                            {
                                policy.tiers[i] = parsed;
                            }
                            else
                            {
                                policy.tiers[i] = PolicyTier::Locked;
                                malformed = true;
                            }
                            matchedKnown = true;
                            break;
                        }
                    }
                    // Unknown future keys are gracefully ignored (forward-compatible).
                    (void)matchedKnown;
                }
            }
        }

        if (sep == std::string_view::npos)
        {
            break;
        }
        pos = sep + 1;
    }

    if (outHadMalformed != nullptr)
    {
        *outHadMalformed = malformed;
    }
    return policy;
}
} // namespace GameLogic::MuHelper
