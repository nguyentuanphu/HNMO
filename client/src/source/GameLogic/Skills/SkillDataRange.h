#pragma once

// Whether the client has data for a skill number the server sends. SkillAttribute (skill_eng.bmd) holds MAX_SKILLS
// entries (650), and the skill list, its icons, tooltips and mana checks all read SkillAttribute[number]. The server's
// own skills from 700 up (four per class) are past its end: read there, they drew as white or grey cells with no
// tooltip in the desktop skill list, and read memory that isn't the table. Such a skill is left out of the list.
namespace GameLogic::Skills
{
inline constexpr bool HasClientSkillData(int skillNumber, int skillCount)
{
    return skillNumber >= 0 && skillNumber < skillCount;
}
} // namespace GameLogic::Skills
