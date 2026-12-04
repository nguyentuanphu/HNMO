#pragma once

// The rank 6-9 active skills of the master tree (Blood Storm, Earth Prison, Iron Defense, Cure, Party Healing, Bless,
// Poison Arrow, Summon Satyros, Blind, Blood Howling) and their strengtheners, as one table: which class learns each,
// which request carries it, how it is aimed, what it needs in hand, the caster's action and its effect. The server
// defines them in SkillsInitializer.RankEightActives (HNMO.Persistence).
//
// The number the hero learned (a strengthener's own number: 346, 497, ...) is what goes on the wire: both requests
// carry the skill as a 16-bit number (TargetedSkill 0x19 and AreaSkill 0x1E, SkillId at offset 3), and the server
// echoes that number back. The base skill only chooses the behaviour below.

#include "Core/Globals/_enum.h"

#include <array>

namespace GameLogic::Skills::MasterActives
{
// How a rank 6-9 active skill is aimed and which request carries it.
enum class CastShape
{
    None,
    // AreaSkill (0x1E) at the aimed cell (the selected target's, else the clicked ground) with the target as the
    // extra target: the server's AreaSkillAutomaticHits with a target area of 3 tiles around that cell.
    AreaAtTarget,
    // TargetedSkill (0x19) on the caster: a buff only the caster gets (the server's ImplicitPlayer / Self).
    SelfBuff,
    // TargetedSkill on the selected player, else on the caster (the server's Explicit / Player: any player, the
    // caster included).
    FriendlyOrSelf,
    // TargetedSkill on the caster: the summon appears next to the elf.
    Summon,
    // TargetedSkill on the selected monster or player.
    EnemyTarget,
};

// What the hand must hold for the cast.
enum class WeaponNeed
{
    None,
    // A melee weapon in the right hand (no staff or book).
    Melee,
    // A bow or crossbow and arrows or bolts.
    Bow,
};

// The caster's action.
enum class CasterAction
{
    None,
    // The wheel swing of the knight's Twisting Slash.
    Wheel,
    // The Dark Lord's raised-arms buff pose (as Swell Life).
    Vitality,
    // The Rage Fighter's party-buff roar.
    Roar,
    // A bow shot.
    BowShot,
    // The Summoner's curse pose (as Sleep).
    Curse,
    // The class's spell-casting pose.
    Magic,
};

// The effect shown where the skill lands. Each is built from the client's existing effects, not new art.
enum class Look
{
    None,
    BloodStorm,
    EarthPrison,
    IronDefense,
    Cure,
    PartyHealing,
    Bless,
    PoisonArrow,
    Summon,
    Blind,
    BloodHowling,
};

// Bits of the base classes that learn a skill.
enum ClassBit : unsigned
{
    ClassWizard = 1u << CLASS_WIZARD,
    ClassKnight = 1u << CLASS_KNIGHT,
    ClassElf = 1u << CLASS_ELF,
    ClassDark = 1u << CLASS_DARK,
    ClassDarkLord = 1u << CLASS_DARK_LORD,
    ClassSummoner = 1u << CLASS_SUMMONER,
    ClassRageFighter = 1u << CLASS_RAGEFIGHTER,
};

struct Entry
{
    ActionSkillType number;
    ActionSkillType base;
    // The server's classes: Blade Master and Duel Master Blood Storm, Grand Master and Duel Master Earth Prison, Lord
    // Emperor Iron Defense, High Elf Cure, Party Healing, Bless, Poison Arrow and Summon Satyros, Dimension Master
    // Blind, Fist Master Blood Howling.
    unsigned classes;
    CastShape shape;
    WeaponNeed weapon;
    // The server's range in tiles (0 for the skills on the caster). Earth Prison's skill data says 0, but the
    // server lets it land up to 3 tiles away, as Blood Storm.
    int serverRange;
    // Whether the hero keeps attacking the target after the cast (the attack skills), or stops.
    bool keepsAutoAttack;
    CasterAction action;
    Look look;
};

inline constexpr std::array<Entry, 18> Table = {{
    {AT_SKILL_BLOOD_STORM, AT_SKILL_BLOOD_STORM, ClassKnight | ClassDark, CastShape::AreaAtTarget, WeaponNeed::Melee, 3, true, CasterAction::Wheel, Look::BloodStorm},
    {AT_SKILL_BLOOD_STORM_STR, AT_SKILL_BLOOD_STORM, ClassKnight | ClassDark, CastShape::AreaAtTarget, WeaponNeed::Melee, 3, true, CasterAction::Wheel, Look::BloodStorm},
    {AT_SKILL_EARTH_PRISON, AT_SKILL_EARTH_PRISON, ClassWizard | ClassDark, CastShape::AreaAtTarget, WeaponNeed::None, 3, true, CasterAction::Magic, Look::EarthPrison},
    {AT_SKILL_EARTH_PRISON_STR, AT_SKILL_EARTH_PRISON, ClassWizard | ClassDark, CastShape::AreaAtTarget, WeaponNeed::None, 3, true, CasterAction::Magic, Look::EarthPrison},
    {AT_SKILL_IRON_DEFENSE, AT_SKILL_IRON_DEFENSE, ClassDarkLord, CastShape::SelfBuff, WeaponNeed::None, 0, false, CasterAction::Vitality, Look::IronDefense},
    {AT_SKILL_IRON_DEFENSE_STR, AT_SKILL_IRON_DEFENSE, ClassDarkLord, CastShape::SelfBuff, WeaponNeed::None, 0, false, CasterAction::Vitality, Look::IronDefense},
    {AT_SKILL_CURE, AT_SKILL_CURE, ClassElf, CastShape::FriendlyOrSelf, WeaponNeed::None, 6, false, CasterAction::Magic, Look::Cure},
    {AT_SKILL_PARTY_HEALING, AT_SKILL_PARTY_HEALING, ClassElf, CastShape::FriendlyOrSelf, WeaponNeed::None, 6, false, CasterAction::Magic, Look::PartyHealing},
    {AT_SKILL_PARTY_HEALING_STR, AT_SKILL_PARTY_HEALING, ClassElf, CastShape::FriendlyOrSelf, WeaponNeed::None, 6, false, CasterAction::Magic, Look::PartyHealing},
    {AT_SKILL_BLESS, AT_SKILL_BLESS, ClassElf, CastShape::FriendlyOrSelf, WeaponNeed::None, 6, false, CasterAction::Magic, Look::Bless},
    {AT_SKILL_BLESS_STR, AT_SKILL_BLESS, ClassElf, CastShape::FriendlyOrSelf, WeaponNeed::None, 6, false, CasterAction::Magic, Look::Bless},
    {AT_SKILL_POISON_ARROW, AT_SKILL_POISON_ARROW, ClassElf, CastShape::EnemyTarget, WeaponNeed::Bow, 6, true, CasterAction::BowShot, Look::PoisonArrow},
    {AT_SKILL_POISON_ARROW_STR, AT_SKILL_POISON_ARROW, ClassElf, CastShape::EnemyTarget, WeaponNeed::Bow, 6, true, CasterAction::BowShot, Look::PoisonArrow},
    {AT_SKILL_SUMMON_SATYROS, AT_SKILL_SUMMON_SATYROS, ClassElf, CastShape::Summon, WeaponNeed::None, 0, false, CasterAction::Magic, Look::Summon},
    {AT_SKILL_BLIND, AT_SKILL_BLIND, ClassSummoner, CastShape::EnemyTarget, WeaponNeed::None, 3, false, CasterAction::Curse, Look::Blind},
    {AT_SKILL_BLIND_STR, AT_SKILL_BLIND, ClassSummoner, CastShape::EnemyTarget, WeaponNeed::None, 3, false, CasterAction::Curse, Look::Blind},
    {AT_SKILL_BLOOD_HOWLING, AT_SKILL_BLOOD_HOWLING, ClassRageFighter, CastShape::SelfBuff, WeaponNeed::None, 0, false, CasterAction::Roar, Look::BloodHowling},
    {AT_SKILL_BLOOD_HOWLING_STR, AT_SKILL_BLOOD_HOWLING, ClassRageFighter, CastShape::SelfBuff, WeaponNeed::None, 0, false, CasterAction::Roar, Look::BloodHowling},
}};

// The table's row of a skill number, else null.
[[nodiscard]] constexpr const Entry* Find(int skill) noexcept
{
    for (const Entry& entry : Table)
    {
        if (entry.number == skill)
        {
            return &entry;
        }
    }
    return nullptr;
}

// The skill a rank 6-9 active skill or strengthener behaves as (a strengthener as its active skill), else
// AT_SKILL_UNDEFINED for every other skill.
[[nodiscard]] constexpr ActionSkillType BaseOf(int skill) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr ? entry->base : AT_SKILL_UNDEFINED;
}

[[nodiscard]] constexpr bool IsMasterActive(int skill) noexcept
{
    return Find(skill) != nullptr;
}

// Whether a hero of this base class learns the skill.
[[nodiscard]] constexpr bool IsLearnedBy(int skill, int baseClass) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr && baseClass >= 0 && baseClass < 32 && (entry->classes & (1u << baseClass)) != 0;
}

[[nodiscard]] constexpr CastShape ShapeOf(int skill) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr ? entry->shape : CastShape::None;
}

// Whether the cast goes out as an AreaSkill request (0x1E); the others are TargetedSkill requests (0x19).
[[nodiscard]] constexpr bool UsesAreaRequest(int skill) noexcept
{
    return ShapeOf(skill) == CastShape::AreaAtTarget;
}

[[nodiscard]] constexpr WeaponNeed WeaponOf(int skill) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr ? entry->weapon : WeaponNeed::None;
}

[[nodiscard]] constexpr bool NeedsMeleeWeapon(int skill) noexcept
{
    return WeaponOf(skill) == WeaponNeed::Melee;
}

[[nodiscard]] constexpr bool NeedsBow(int skill) noexcept
{
    return WeaponOf(skill) == WeaponNeed::Bow;
}

[[nodiscard]] constexpr bool KeepsAutoAttack(int skill) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr && entry->keepsAutoAttack;
}

[[nodiscard]] constexpr int ServerCastRange(int skill) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr ? entry->serverRange : 0;
}

// The range the hero casts from: the skill data's distance, but never less than the server's range.
[[nodiscard]] constexpr float CastRange(int skill, float dataDistance) noexcept
{
    const auto server = static_cast<float>(ServerCastRange(skill));
    return dataDistance > server ? dataDistance : server;
}

[[nodiscard]] constexpr CasterAction ActionOf(int skill) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr ? entry->action : CasterAction::None;
}

[[nodiscard]] constexpr Look LookOf(int skill) noexcept
{
    const Entry* entry = Find(skill);
    return entry != nullptr ? entry->look : Look::None;
}

// Whether a cast may be aimed at a party member through the member's party card (Cure, Party Healing, Bless).
[[nodiscard]] constexpr bool TargetsPartyMember(int skill) noexcept
{
    return ShapeOf(skill) == CastShape::FriendlyOrSelf;
}

// The key a TargetedSkill carries. Self buffs and the summon: the caster. Cure, Party Healing and Bless: the selected
// player when there is one alive, else the caster (the server takes any player, the caster included). Enemy skills:
// the selected target, or -1 (no cast) without one.
[[nodiscard]] constexpr int TargetKeyFor(int skill, int casterKey, bool selectedIsLivePlayer, bool selectedIsAttackable,
                                         int selectedKey) noexcept
{
    switch (ShapeOf(skill))
    {
    case CastShape::SelfBuff:
    case CastShape::Summon:
        return casterKey;
    case CastShape::FriendlyOrSelf:
        return selectedIsLivePlayer ? selectedKey : casterKey;
    case CastShape::EnemyTarget:
        return selectedIsAttackable ? selectedKey : -1;
    default:
        return -1;
    }
}
} // namespace GameLogic::Skills::MasterActives
