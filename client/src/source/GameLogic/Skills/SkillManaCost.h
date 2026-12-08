#pragma once

// The mana a skill costs at its master level, as the server charges it (AttackableExtensions.GetRequiredValue,
// MasterSkillExtensions.CalculateManaRateValue): a master skill learned at level 1-20 costs its base mana plus
// base * rate(level), where rate(level) = (2 + ((level - 30)^3 + 25000) / 499 / 6) * 1.5 / 100 and the extra mana is
// cut to a whole number. Level 0 (a skill which is not a master skill) and levels above 20 add nothing.
// Example: Blind Strengthener (126 mana) at level 20 costs 126 + 18 = 144.
namespace GameLogic::Skills
{
inline constexpr int MasterSkillMaximumLevel = 20;

// The server's per-level mana rate, a fraction (0.15 at level 20); 0 outside 1-20.
inline float MasterSkillManaRate(int level)
{
    if (level <= 0 || level > MasterSkillMaximumLevel)
        return 0.f;

    const double offset = static_cast<double>(level) - 30.0;
    const double percent = (2.0 + ((offset * offset * offset + 25000.0) / 499.0) / 6.0) * 1.5;
    // The server keeps the formula's result as a float and divides it as a float.
    return static_cast<float>(percent) / 100.f;
}

// The mana the server takes for a skill with baseMana (SKILL_ATTRIBUTE::Mana) learned at level.
inline int MasterSkillManaCost(int baseMana, int level)
{
    const int extra = static_cast<int>(static_cast<float>(baseMana) * MasterSkillManaRate(level));
    return baseMana + extra;
}

// Applies the server's ManaUsageReduction factor (percentage 0..100 from Master Skills 357/604,
// matching AttackableExtensions.GetRequiredValue's (int)(cost * (1 - reduction))).
inline int ApplyManaUsageReduction(int manaCost, float reductionPercent)
{
    if (manaCost <= 0 || reductionPercent <= 0.f)
        return manaCost;
    const float factor = 1.0f - (reductionPercent / 100.0f);
    if (factor <= 0.f)
        return 0;
    return static_cast<int>(static_cast<float>(manaCost) * factor);
}
} // namespace GameLogic::Skills
