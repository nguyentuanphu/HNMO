#include <doctest/doctest.h>

#include "GameLogic/MuHelper/AutoPlayPolicyMapper.h"

using GameLogic::MuHelper::AutoPlayFeature;
using GameLogic::MuHelper::AutoPlayHostPolicy;
using GameLogic::MuHelper::ClampPolicyTier;
using GameLogic::MuHelper::DeserializeAutoPlayPolicy;
using GameLogic::MuHelper::EvaluateFeatureAccess;
using GameLogic::MuHelper::PolicyTier;
using GameLogic::MuHelper::SerializeAutoPlayPolicy;

TEST_CASE("AutoPlayPolicyMapper handles all-free, partial-VIP, and all-locked policies in EN and VI")
{
    AutoPlayHostPolicy policy;
    policy.enabled = true;
    policy.tiers[static_cast<std::size_t>(AutoPlayFeature::Patrol)] = PolicyTier::Vip;
    policy.tiers[static_cast<std::size_t>(AutoPlayFeature::BossFocus)] = PolicyTier::Locked;

    // Free feature allowed for everyone
    CHECK(EvaluateFeatureAccess(policy, AutoPlayFeature::ManaSdPotions, false, false).allowed);

    // VIP feature denied for non-VIP with EN/VI badges, allowed for VIP
    const auto vipEn = EvaluateFeatureAccess(policy, AutoPlayFeature::Patrol, false, false);
    CHECK_FALSE(vipEn.allowed);
    CHECK(vipEn.badgeText == "VIP Only");

    const auto vipVi = EvaluateFeatureAccess(policy, AutoPlayFeature::Patrol, false, true);
    CHECK_FALSE(vipVi.allowed);
    CHECK(vipVi.badgeText == "Chỉ dành cho VIP");

    CHECK(EvaluateFeatureAccess(policy, AutoPlayFeature::Patrol, true, false).allowed);

    // Locked feature denied even for VIP
    const auto lockedVi = EvaluateFeatureAccess(policy, AutoPlayFeature::BossFocus, true, true);
    CHECK_FALSE(lockedVi.allowed);
    CHECK(lockedVi.badgeText == "Chủ server đã tắt");

    // Global disable locks all features
    policy.enabled = false;
    CHECK_FALSE(EvaluateFeatureAccess(policy, AutoPlayFeature::ManaSdPotions, true, false).allowed);
}

TEST_CASE("AutoPlayPolicyMapper round-trips serialized policy and clamps raw tiers")
{
    CHECK(ClampPolicyTier(-5) == PolicyTier::Free);
    CHECK(ClampPolicyTier(1) == PolicyTier::Vip);
    CHECK(ClampPolicyTier(99) == PolicyTier::Locked);

    AutoPlayHostPolicy src;
    src.enabled = true;
    src.tiers[static_cast<std::size_t>(AutoPlayFeature::JewelDeposit)] = PolicyTier::Vip;
    src.tiers[static_cast<std::size_t>(AutoPlayFeature::ExtrasTown)] = PolicyTier::Locked;

    bool malformed = true;
    const AutoPlayHostPolicy dst = DeserializeAutoPlayPolicy(SerializeAutoPlayPolicy(src), &malformed);
    CHECK_FALSE(malformed);
    CHECK(dst.enabled);
    CHECK(dst.tiers[static_cast<std::size_t>(AutoPlayFeature::JewelDeposit)] == PolicyTier::Vip);
    CHECK(dst.tiers[static_cast<std::size_t>(AutoPlayFeature::ExtrasTown)] == PolicyTier::Locked);
}

TEST_CASE("AutoPlayPolicyMapper handles malformed payloads and ignores unknown future flags")
{
    bool malformed = false;
    const AutoPlayHostPolicy parsed = DeserializeAutoPlayPolicy(
        "enabled=1;patrol=vip;future_feature_2027=experimental;bad_entry_without_equals;boss_focus=bogus", &malformed);

    CHECK(malformed);
    CHECK(parsed.enabled);
    CHECK(parsed.tiers[static_cast<std::size_t>(AutoPlayFeature::Patrol)] == PolicyTier::Vip);
    CHECK(parsed.tiers[static_cast<std::size_t>(AutoPlayFeature::BossFocus)] == PolicyTier::Locked);

    // Forward-compatible extra flags alone do not mark payload malformed.
    bool futureMalformed = true;
    const AutoPlayHostPolicy futureOnly =
        DeserializeAutoPlayPolicy("enabled=1;patrol=free;future_flag_v2=1", &futureMalformed);
    CHECK_FALSE(futureMalformed);
    CHECK(futureOnly.tiers[static_cast<std::size_t>(AutoPlayFeature::Patrol)] == PolicyTier::Free);
}
